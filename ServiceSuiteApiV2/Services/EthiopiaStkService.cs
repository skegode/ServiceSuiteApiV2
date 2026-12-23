using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using ServiceSuiteApiV2.Helpers;
using ServiceSuiteApiV2.Models;

namespace ServiceSuiteApiV2
{
    // Customer-repayment STK push for Ethiopia (Safaricom ET). Separate end to end from StkService,
    // which only tops up an entity's own SMS units. Ethiopia's API differs from Kenya's: v3 STK
    // endpoint, SHA256-based password, v1/token/generate OAuth path, 251-format phone numbers.
    public class EthiopiaStkService : IEthiopiaStkService
    {
        private readonly IConfiguration _config;
        private readonly IHttpClientFactory _httpClientFactory;

        public EthiopiaStkService(IConfiguration config, IHttpClientFactory httpClientFactory)
        {
            _config = config;
            _httpClientFactory = httpClientFactory;
        }

        public async Task<(bool Success, string Message)> InitiateStkPushAsync(int loanId, int borrowerId, decimal amount, int requestingEntityId, string? phoneNumber = null)
        {
            if (amount <= 0) return (false, "Amount must be greater than zero.");

            var constr = _config.GetConnectionString("DefaultConnection")!;
            await using var conn = new SqlConnection(constr);

            LoanBorrowerRow? loan;
            if (loanId > 0)
            {
                loan = await conn.QueryFirstOrDefaultAsync<LoanBorrowerRow>("""
                    SELECT l.ID AS LoanId, l.EntityId, l.BorrowerId, l.LoanBalance, b.AccountNo
                    FROM Loans l JOIN Borrowers b ON b.ID = l.BorrowerId
                    WHERE l.ID = @loanId
                    """, new { loanId });
                if (loan == null) return (false, "Loan not found.");
            }
            else
            {
                // No loan yet — e.g. an upfront fee due before approval. Resolve identity
                // straight off the borrower: Payments.LoanId will go in as 0, and
                // RepaymentTrigger already credits a payment with no matching active loan
                // to the borrower's own AccountSavings balance instead, so a loan isn't
                // required to take the payment.
                loan = await conn.QueryFirstOrDefaultAsync<LoanBorrowerRow>("""
                    SELECT 0 AS LoanId, b.EntityId, b.ID AS BorrowerId, CAST(0 AS NUMERIC(18,2)) AS LoanBalance, b.AccountNo
                    FROM Borrowers b
                    WHERE b.ID = @borrowerId
                    """, new { borrowerId });
                if (loan == null) return (false, "Borrower not found.");
            }

            if (loan.EntityId != requestingEntityId) return (false, "This borrower does not belong to your entity.");
            if (string.IsNullOrWhiteSpace(loan.AccountNo)) return (false, "Borrower has no account/phone number on file.");

            var p = await conn.QueryFirstOrDefaultAsync<EthiopiaStkParamsDto>("""
                SELECT ConsumerKey, ConsumerSecret, ShortCode, Passkey, CallbackUrl, BaseUrl
                FROM Transactions.dbo.StkEthiopiaParams
                WHERE EntityId = @EntityId
                """, new { loan.EntityId });
            if (p == null) return (false, "Ethiopia STK is not configured for this entity.");

            var d = new Decipher();
            string consumerKey = d.Decripting(p.ConsumerKey).Trim();
            string consumerSecret = d.Decripting(p.ConsumerSecret).Trim();
            string shortCode = d.Decripting(p.ShortCode).Trim();
            string passkey = d.Decripting(p.Passkey).Trim();
            string callbackUrl = d.Decripting(p.CallbackUrl).Trim();
            string baseUrl = p.BaseUrl.TrimEnd('/');

            var token = await GetTokenAsync(baseUrl, consumerKey, consumerSecret);
            if (string.IsNullOrEmpty(token)) return (false, "Failed to obtain OAuth token from Safaricom ET.");

            // The prompt can be sent to someone other than the borrower (e.g. a relative paying on
            // their behalf) — phoneNumber is editable per request. AccountReference always stays the
            // borrower's own AccountNo regardless, since that's what identifies whose account this is;
            // crediting itself doesn't depend on either value (see StkEthiopiaRequests.BorrowerId/LoanId).
            string phone = !string.IsNullOrWhiteSpace(phoneNumber) ? NormalizePhone(phoneNumber) : NormalizePhone(loan.AccountNo);
            string accountRef = loan.AccountNo.Length > 12 ? loan.AccountNo[..12] : loan.AccountNo;
            string timestamp = DateTime.UtcNow.AddHours(3).ToString("yyyyMMddHHmmss"); // EAT
            string password = StkPassword(shortCode, passkey, timestamp);
            string merchantRequestId = "RP" + DateTime.UtcNow.ToString("yyMMddHHmmss") + Random.Shared.Next(1000, 9999);

            var payload = new
            {
                MerchantRequestID = merchantRequestId,
                BusinessShortCode = shortCode,
                Password = password,
                Timestamp = timestamp,
                TransactionType = "CustomerPayBillOnline",
                Amount = (int)Math.Ceiling(amount),
                PartyA = phone,
                PartyB = shortCode,
                PhoneNumber = phone,
                CallBackURL = callbackUrl,
                AccountReference = accountRef,
                TransactionDesc = "Loan Repay"
            };

            try
            {
                var http = _httpClientFactory.CreateClient();
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                var response = await http.PostAsync($"{baseUrl}/mpesa/stkpush/v3/processrequest", content);
                var body = await response.Content.ReadAsStringAsync();

                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                var responseCode = root.TryGetProperty("ResponseCode", out var rc) ? rc.ToString() : null;
                if (responseCode != "0")
                {
                    var desc = root.TryGetProperty("errorMessage", out var em) ? em.ToString()
                             : root.TryGetProperty("ResponseDescription", out var rd) ? rd.ToString() : body;
                    return (false, $"Safaricom ET rejected the request: {desc}");
                }

                string checkoutRequestId = root.GetProperty("CheckoutRequestID").GetString() ?? "";

                await conn.ExecuteAsync("""
                    INSERT INTO Transactions.dbo.StkEthiopiaRequests
                        (CheckoutRequestID, MerchantRequestID, EntityId, LoanId, BorrowerId, PhoneNumber, Amount, ShortCode, Status, CreatedDate)
                    VALUES (@checkoutRequestId, @merchantRequestId, @EntityId, @LoanId, @BorrowerId, @phone, @amount, @shortCode, 'Pending', GETDATE())
                    """, new { checkoutRequestId, merchantRequestId, loan.EntityId, loan.LoanId, loan.BorrowerId, phone, amount, shortCode });

                return (true, $"STK push sent to {phone}. CheckoutRequestID={checkoutRequestId}");
            }
            catch (Exception ex)
            {
                return (false, $"STK push failed: {ex.Message}");
            }
        }

        // Ethiopia: Password = Base64( lowercase-hex( SHA256(ShortCode + Passkey + Timestamp) ) ) — not
        // Kenya's Base64(ShortCode+Passkey+Timestamp). Verified against the sandbox Postman sample.
        private static string StkPassword(string shortCode, string passkey, string timestamp)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(shortCode + passkey + timestamp));
            var hex = Convert.ToHexString(hash).ToLowerInvariant();
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(hex));
        }

        private async Task<string> GetTokenAsync(string baseUrl, string consumerKey, string consumerSecret)
        {
            try
            {
                var http = _httpClientFactory.CreateClient();
                var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{consumerKey}:{consumerSecret}"));
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
                var response = await http.GetAsync($"{baseUrl}/v1/token/generate?grant_type=client_credentials");
                var body = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                return doc.RootElement.GetProperty("access_token").GetString() ?? "";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[EthiopiaStk] OAuth error: {ex.Message}");
                return string.Empty;
            }
        }

        // Borrowers.AccountNo is already stored as 251XXXXXXXXX for this entity; this just guards
        // against a stray leading zero or '+' making it through.
        private static string NormalizePhone(string accountNo)
        {
            var digits = new string(accountNo.Where(char.IsDigit).ToArray());
            if (digits.Length >= 9) return "251" + digits[^9..];
            return digits;
        }

        private class LoanBorrowerRow
        {
            public int LoanId { get; set; }
            public int EntityId { get; set; }
            public int BorrowerId { get; set; }
            public decimal LoanBalance { get; set; }
            public string AccountNo { get; set; } = "";
        }
    }
}

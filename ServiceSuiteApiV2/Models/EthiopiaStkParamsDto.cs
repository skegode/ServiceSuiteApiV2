namespace ServiceSuiteApiV2.Models
{
    public class EthiopiaStkParamsDto
    {
        public string ConsumerKey { get; set; } = "";
        public string ConsumerSecret { get; set; } = "";
        public string ShortCode { get; set; } = "";
        public string Passkey { get; set; } = "";
        public string CallbackUrl { get; set; } = "";
        public string BaseUrl { get; set; } = "";
    }

    public class EthiopiaStkPushRequest
    {
        public int LoanId { get; set; }
        public int BorrowerId { get; set; }
        public decimal Amount { get; set; }

        // Who gets the prompt — editable per request (e.g. a relative paying on the borrower's
        // behalf). Falls back to the borrower's own AccountNo when not supplied. The account
        // reference shown on the prompt, and which borrower/loan the payment is credited to, is
        // always the borrower's own AccountNo/BorrowerId regardless of this value.
        public string? PhoneNumber { get; set; }
    }
}

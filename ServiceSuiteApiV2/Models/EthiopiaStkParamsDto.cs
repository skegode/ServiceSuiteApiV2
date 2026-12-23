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
    }
}

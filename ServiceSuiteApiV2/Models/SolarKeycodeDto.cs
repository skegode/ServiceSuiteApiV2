namespace ServiceSuiteApiV2.Models
{
    public class SolarKeycodeDto
    {
        public string LoanId { get; set; } = "";
        public string DeviceSerial { get; set; } = "";
        public string Keycode { get; set; } = "";
        public int NoOfDays { get; set; }
        public decimal Amount { get; set; }
        public DateTime RequestDate { get; set; }
        public DateTime? ProcessedDate { get; set; }
        public bool IsProcessed { get; set; }
        public string CompletionMessage { get; set; } = "";
    }
}

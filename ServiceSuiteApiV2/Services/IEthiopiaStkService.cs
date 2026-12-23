using ServiceSuiteApiV2.Models;

namespace ServiceSuiteApiV2
{
    public interface IEthiopiaStkService
    {
        Task<(bool Success, string Message)> InitiateStkPushAsync(int loanId, int borrowerId, decimal amount, int requestingEntityId, string? phoneNumber = null);
    }
}

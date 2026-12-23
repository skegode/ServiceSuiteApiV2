using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceSuiteApiV2.Models;

// Customer-repayment STK push for Ethiopia loans — separate route and service from PaymentsController's
// /payments/stk-push, which only tops up an entity's own SMS units.
[ApiController]
[Route("payments/ethiopia")]
[Authorize]
public class EthiopiaPaymentsController : ControllerBase
{
    private readonly ServiceSuiteApiV2.IEthiopiaStkService _ethiopiaStkService;

    private int UserEntityId
    {
        get
        {
            var val = User.FindFirst("EntityId")?.Value
                ?? throw new UnauthorizedAccessException("EntityId missing in token.");
            return int.TryParse(val, out int id)
                ? id
                : throw new UnauthorizedAccessException("EntityId in token is not a valid integer.");
        }
    }

    public EthiopiaPaymentsController(ServiceSuiteApiV2.IEthiopiaStkService ethiopiaStkService)
    {
        _ethiopiaStkService = ethiopiaStkService;
    }

    [HttpPost("stk-push")]
    public async Task<IActionResult> InitiateStkPush([FromBody] EthiopiaStkPushRequest request)
    {
        if (request.LoanId <= 0 && request.BorrowerId <= 0)
            return BadRequest(new ApiResponse<string> { Success = false, Message = "LoanId or BorrowerId is required." });

        var (success, message) = await _ethiopiaStkService.InitiateStkPushAsync(request.LoanId, request.BorrowerId, request.Amount, UserEntityId, request.PhoneNumber);

        if (!success)
            return StatusCode(500, new ApiResponse<string> { Success = false, Message = message });

        return Ok(new ApiResponse<string> { Success = true, Message = message });
    }
}

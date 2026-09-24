using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;

namespace MoveVN.Api.Controllers;

[AllowAnonymous]
[Route("api/config")]
public class PublicConfigController : BaseApiController
{
    private readonly ISystemConfigService _systemConfigService;

    public PublicConfigController(ISystemConfigService systemConfigService)
    {
        _systemConfigService = systemConfigService;
    }

    [HttpGet("public")]
    public async Task<ActionResult<ApiResponse<PublicConfigResponse>>> GetPublic(CancellationToken cancellationToken)
    {
        var response = new PublicConfigResponse
        {
            PendingAutoCancelHours = await _systemConfigService.GetIntAsync(SystemConfigKeys.AutoCancelHours, 24, cancellationToken),
            ExtTopupPayWindowHours = await _systemConfigService.GetIntAsync(SystemConfigKeys.ExtTopupPayWindowHours, 24, cancellationToken),
        };
        return Success(response);
    }
}

public class PublicConfigResponse
{
    public int PendingAutoCancelHours { get; set; }
    public int ExtTopupPayWindowHours { get; set; }
}
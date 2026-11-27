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
            DeliveryFreeRadiusKm = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.DeliveryFreeRadiusKm, 5m, cancellationToken),
            DeliveryFeePerKm = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.DeliveryFeePerKm, 10000m, cancellationToken),
            DeliveryMaxRadiusKm = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.DeliveryMaxRadiusKm, 50m, cancellationToken),
            WithdrawalMinAmount = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.WithdrawalMinAmount, 5000m, cancellationToken),
            WithdrawalMaxAmount = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.WithdrawalMaxAmount, 100_000_000m, cancellationToken),
            GpsTrackingEnabled = await _systemConfigService.GetBoolAsync(SystemConfigKeys.GpsTrackingEnabled, false, cancellationToken),
        };
        return Success(response);
    }
}

public class PublicConfigResponse
{
    public int PendingAutoCancelHours { get; set; }
    public int ExtTopupPayWindowHours { get; set; }
    public decimal DeliveryFreeRadiusKm { get; set; }
    public decimal DeliveryFeePerKm { get; set; }
    public decimal DeliveryMaxRadiusKm { get; set; }
    public decimal WithdrawalMinAmount { get; set; }
    public decimal WithdrawalMaxAmount { get; set; }
    public bool GpsTrackingEnabled { get; set; }
}
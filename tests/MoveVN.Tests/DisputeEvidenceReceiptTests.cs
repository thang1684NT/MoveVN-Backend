using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;

namespace MoveVN.Tests;

public class DisputeEvidenceReceiptTests
{
    private sealed class CurrentUser : ICurrentUserContext { public long? UserId => 10; }
    public class ServiceProxy : DispatchProxy
    {
        public int Creates;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == "CreateAsync") { Creates++; return Task.FromResult(new DisputeDetailResponse { Id = 7 }); }
            throw new NotSupportedException();
        }
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("missing")]
    [InlineData("tampered")]
    [InlineData("expired")]
    [InlineData("another-user")]
    [InlineData("different-url")]
    public async Task EvidenceReceipt_OnlyValidOwnUploadReachesDisputeCreation(string scenario)
    {
        var protection = new EphemeralDataProtectionProvider();
        var service = DispatchProxy.Create<IDisputeService, ServiceProxy>();
        var spy = (ServiceProxy)service;
        var controller = new DisputesController(service, new CurrentUser(), null!, protection, null!) {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Customer")], "test"))
            } }
        };
        const string url = "https://example.com/own-upload.jpg";
        var token = protection.CreateProtector("MoveVN.DisputeEvidence.v1").Protect(JsonSerializer.Serialize(new {
            UserId = scenario == "another-user" ? 20 : 10,
            Url = scenario == "different-url" ? "https://example.com/another.jpg" : url,
            ExpiresAt = scenario == "expired" ? DateTime.UtcNow.AddMinutes(-1) : DateTime.UtcNow.AddMinutes(30)
        }));
        var request = new CreateDisputeRequest {
            BookingId = 77, ReportType = "Other", Description = "Evidence",
            EvidenceUrls = url,
            EvidenceUploadTokens = scenario == "missing" ? [] : [scenario == "tampered" ? "invalid-token" : token]
        };
        if (scenario == "valid")
        {
            await controller.Create(request, default);
            spy.Creates.Should().Be(1);
        }
        else
        {
            await Assert.ThrowsAsync<ValidationException>(() => controller.Create(request, default));
            spy.Creates.Should().Be(0);
        }
    }
}

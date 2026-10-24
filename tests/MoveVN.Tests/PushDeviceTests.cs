using System.ComponentModel.DataAnnotations;
using MoveVN.Api.Controllers;
using MoveVN.Api.Services;

namespace MoveVN.Tests;

public class PushDeviceTests
{
    [Theory]
    [InlineData("ExpoPushToken[device_1-abc]", "android", true)]
    [InlineData("ExponentPushToken[device_1-abc]", "ios", true)]
    [InlineData("firebase-token", "android", false)]
    [InlineData("ExpoPushToken[valid]", "web", false)]
    [InlineData("ExpoPushToken[]", "ios", false)]
    public void RegistrationValidatesProviderAndPlatform(string token, string platform, bool expected)
    {
        var request = new PushDevicesController.RegisterDeviceRequest { DeviceId = "device-12345", Token = token, Platform = platform };
        Assert.Equal(expected, Validator.TryValidateObject(request, new ValidationContext(request), [], true));
    }

    [Fact]
    public void ReplayUsesSameDeliveryButAnotherDeviceOrNotificationGetsItsOwnDelivery()
    {
        Assert.Equal(BookingPushBackgroundService.DeliveryId(42, "device-a"), BookingPushBackgroundService.DeliveryId(42, "device-a"));
        Assert.NotEqual(BookingPushBackgroundService.DeliveryId(42, "device-a"), BookingPushBackgroundService.DeliveryId(43, "device-a"));
        Assert.NotEqual(BookingPushBackgroundService.DeliveryId(42, "device-a"), BookingPushBackgroundService.DeliveryId(42, "device-b"));
    }
}

using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.VehicleBrands.DTOs;
using MoveVN.Application.Modules.VehicleModels.DTOs;
using MoveVN.Application.Modules.VehicleModelVariants.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public class VehicleCatalogUpdateTests
{
    [Fact]
    public async Task Update_brand_trims_name_and_normalizes_type()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = BrandRequest();
        request.Name = " Honda New ";
        request.VehicleType = "Motorcycle";

        var response = await fixture.Brands.UpdateAsync(1, request);

        Assert.Equal("Honda New", response.Name);
        Assert.Equal("Motorbike", response.VehicleType);
        Assert.True(response.IsActive);
    }

    [Fact]
    public async Task Deactivate_brand_cascades_to_active_models_and_variants()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = BrandRequest();
        request.IsActive = false;

        var response = await fixture.Brands.UpdateAsync(1, request);

        Assert.False(response.IsActive);
        Assert.False((await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive);
        Assert.False((await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive);
        Assert.True((await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 11)).IsActive);
    }

    [Fact]
    public async Task Reactivate_brand_does_not_reactivate_child_catalog_entries()
    {
        await using var fixture = new VehicleCatalogFixture();
        (await fixture.Context.VehicleBrand.SingleAsync(brand => brand.Id == 1)).IsActive = false;
        (await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive = false;
        (await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive = false;
        await fixture.Context.SaveChangesAsync();

        var response = await fixture.Brands.UpdateAsync(1, BrandRequest());

        Assert.True(response.IsActive);
        Assert.False((await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive);
        Assert.False((await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive);
    }

    [Fact]
    public async Task Update_missing_brand_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Brands.UpdateAsync(999, BrandRequest()));

        Assert.Equal("BRAND_8001", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_model_name_under_active_brand()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = ModelRequest();
        request.Name = "  Winner X 2025  ";

        var response = await fixture.Models.UpdateAsync(10, request);

        Assert.Equal("Winner X 2025", response.Name);
        Assert.Equal("Honda", response.BrandName);
        Assert.True(response.IsActive);
    }

    [Fact]
    public async Task Move_model_to_another_active_brand()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = ModelRequest();
        request.BrandId = 2;

        var response = await fixture.Models.UpdateAsync(10, request);

        Assert.Equal(2, response.BrandId);
        Assert.Equal("Toyota", response.BrandName);
        Assert.Equal("Car", response.VehicleType);
    }

    [Fact]
    public async Task Deactivate_model_cascades_to_active_variant()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = ModelRequest();
        request.IsActive = false;

        var response = await fixture.Models.UpdateAsync(10, request);

        Assert.False(response.IsActive);
        Assert.False((await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive);
    }

    [Fact]
    public async Task Reactivate_model_does_not_reactivate_variant()
    {
        await using var fixture = new VehicleCatalogFixture();
        (await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive = false;
        (await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive = false;
        await fixture.Context.SaveChangesAsync();

        var response = await fixture.Models.UpdateAsync(10, ModelRequest());

        Assert.True(response.IsActive);
        Assert.False((await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive);
    }

    [Fact]
    public async Task Update_missing_model_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Models.UpdateAsync(999, ModelRequest()));

        Assert.Equal("MODEL_8101", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_model_with_missing_brand_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = ModelRequest();
        request.BrandId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Models.UpdateAsync(10, request));

        Assert.Equal("BRAND_8001", exception.ErrorCode.Code);
        Assert.Equal(1, (await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).BrandId);
    }

    [Fact]
    public async Task Activate_model_under_inactive_brand_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        (await fixture.Context.VehicleBrand.SingleAsync(brand => brand.Id == 1)).IsActive = false;
        (await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive = false;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Models.UpdateAsync(10, ModelRequest()));

        Assert.Equal("BRAND_8002", exception.ErrorCode.Code);
        Assert.False((await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive);
    }

    [Fact]
    public async Task Update_and_reactivate_variant_specification()
    {
        await using var fixture = new VehicleCatalogFixture();
        (await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive = false;
        await fixture.Context.SaveChangesAsync();
        var request = VariantRequest();
        request.Name = "ABS Pro";
        request.EngineCapacity = "160cc";
        request.RequiredLicenseClassId = 7;

        var response = await fixture.Variants.UpdateAsync(20, request);

        Assert.True(response.IsActive);
        Assert.Equal("ABS Pro", response.Name);
        Assert.Equal("160cc", response.EngineCapacity);
        Assert.Equal("A1", response.RequiredLicenseClassCode);
    }

    [Fact]
    public async Task Updating_bike_type_reindexes_vehicles_using_the_variant()
    {
        await using var fixture = new VehicleCatalogFixture();
        fixture.Context.Vehicles.Add(new Vehicle
        {
            Id = 100,
            OwnerId = 1,
            BrandId = 1,
            ModelId = 10,
            VariantId = 20,
            VehicleType = "Motorbike",
            Year = 2025,
            Address = "Đà Nẵng",
            LicensePlate = "43-A1 12345",
            Status = VehicleStatus.Approved
        });
        await fixture.Context.SaveChangesAsync();

        var request = VariantRequest();
        request.BikeType = "Clutch";
        await fixture.Variants.UpdateAsync(20, request);

        Assert.Equal([100L], fixture.EnqueuedVehicleIds);

        await fixture.Variants.UpdateAsync(20, request);
        Assert.Equal([100L], fixture.EnqueuedVehicleIds);
    }

    [Fact]
    public async Task Move_variant_to_another_model_with_matching_vehicle_type()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = VariantRequest();
        request.ModelId = 11;
        request.VehicleType = "Car";

        var response = await fixture.Variants.UpdateAsync(20, request);

        Assert.Equal(11, response.ModelId);
        Assert.Equal("Vios", response.ModelName);
        Assert.Equal("Toyota", response.BrandName);
        Assert.Equal("Car", response.VehicleType);
    }

    [Fact]
    public async Task Deactivate_variant()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = VariantRequest();
        request.IsActive = false;

        var response = await fixture.Variants.UpdateAsync(20, request);

        Assert.False(response.IsActive);
        Assert.False((await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive);
    }

    [Fact]
    public async Task Activate_variant_under_inactive_model_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        (await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive = false;
        (await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive = false;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.UpdateAsync(20, VariantRequest()));

        Assert.Equal("MODEL_8102", exception.ErrorCode.Code);
        Assert.False((await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).IsActive);
    }

    [Fact]
    public async Task Update_missing_variant_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.UpdateAsync(999, VariantRequest()));

        Assert.Equal("VARIANT_8201", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_variant_with_missing_model_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = VariantRequest();
        request.ModelId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.UpdateAsync(20, request));

        Assert.Equal("MODEL_8101", exception.ErrorCode.Code);
        Assert.Equal(10, (await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).ModelId);
    }

    [Fact]
    public async Task Update_variant_with_type_mismatching_brand_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = VariantRequest();
        request.VehicleType = "Car";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.UpdateAsync(20, request));

        Assert.Equal("MODEL_8101", exception.ErrorCode.Code);
        Assert.Equal("Motorbike", (await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == 20)).VehicleType);
    }

    [Fact]
    public async Task Update_variant_with_missing_license_class_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = VariantRequest();
        request.RequiredLicenseClassId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.UpdateAsync(20, request));

        Assert.Equal("LICENSE_8301", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_variant_normalizes_motorcycle_alias()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = VariantRequest();
        request.VehicleType = "Motorcycle";

        var response = await fixture.Variants.UpdateAsync(20, request);

        Assert.Equal("Motorbike", response.VehicleType);
    }

    [Fact]
    public async Task Update_model_to_duplicate_name_under_same_brand_is_allowed_in_current_service()
    {
        await using var fixture = new VehicleCatalogFixture();
        var request = ModelRequest();
        request.Name = "Winner X";

        var response = await fixture.Models.UpdateAsync(11, request);

        Assert.Equal("Winner X", response.Name);
        var model = await fixture.Context.VehicleModel.SingleAsync(item => item.Id == 11);
        Assert.Equal(1, model.BrandId);
        Assert.Equal("Winner X", model.Name);
    }

    private static UpdateVehicleBrandRequest BrandRequest() => new()
    {
        Name = "Honda", VehicleType = "Motorbike", IsActive = true
    };

    private static UpdateVehicleModelRequest ModelRequest() => new()
    {
        BrandId = 1, Name = "Winner X", IsActive = true
    };

    private static UpdateVehicleModelVariantRequest VariantRequest() => new()
    {
        ModelId = 10, Name = "ABS", VehicleType = "Motorbike", IsActive = true
    };
}

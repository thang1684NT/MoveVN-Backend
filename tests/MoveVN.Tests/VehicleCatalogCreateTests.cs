using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.VehicleBrands.DTOs;
using MoveVN.Application.Modules.VehicleModels.DTOs;
using MoveVN.Application.Modules.VehicleModelVariants.DTOs;

namespace MoveVN.Tests;

public class VehicleCatalogCreateTests
{
    [Fact]
    public async Task Create_brand_trims_name_and_vehicle_type()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Brands.CreateAsync(new CreateVehicleBrandRequest
        {
            Name = " Yamaha ", VehicleType = " Motorbike "
        });

        Assert.Equal("Yamaha", response.Name);
        Assert.Equal("Motorbike", response.VehicleType);
        Assert.True(response.IsActive);
        Assert.Equal("Yamaha", (await fixture.Context.VehicleBrand.SingleAsync(brand => brand.Id == response.Id)).Name);
    }

    [Fact]
    public async Task Create_brand_normalizes_motorcycle_alias()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Brands.CreateAsync(new CreateVehicleBrandRequest
        {
            Name = "Suzuki", VehicleType = "Motorcycle"
        });

        Assert.Equal("Motorbike", response.VehicleType);
        Assert.True(response.IsActive);
    }

    [Fact]
    public async Task Create_brand_with_blank_vehicle_type_is_accepted_in_current_service()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Brands.CreateAsync(new CreateVehicleBrandRequest
        {
            Name = "No Type Brand", VehicleType = "  "
        });

        Assert.Equal(string.Empty, response.VehicleType);
        Assert.True(response.IsActive);
        Assert.Equal(3, await fixture.Context.VehicleBrand.CountAsync());
    }

    [Fact]
    public async Task Create_model_under_active_brand()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Models.CreateAsync(new CreateVehicleModelRequest
        {
            BrandId = 1, Name = "Air Blade"
        });

        Assert.Equal(1, response.BrandId);
        Assert.Equal("Honda", response.BrandName);
        Assert.Equal("Motorbike", response.VehicleType);
        Assert.True(response.IsActive);
        Assert.Equal("Air Blade", (await fixture.Context.VehicleModel.SingleAsync(model => model.Id == response.Id)).Name);
    }

    [Fact]
    public async Task Create_model_trims_name()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Models.CreateAsync(new CreateVehicleModelRequest
        {
            BrandId = 1, Name = "  Air Blade  "
        });

        Assert.Equal("Air Blade", response.Name);
    }

    [Fact]
    public async Task Create_model_with_missing_brand_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Models.CreateAsync(new CreateVehicleModelRequest
        {
            BrandId = 999, Name = "Ghost Model"
        }));

        Assert.Equal("BRAND_8001", exception.ErrorCode.Code);
        Assert.Equal(2, await fixture.Context.VehicleModel.CountAsync());
    }

    [Fact]
    public async Task Create_model_under_inactive_brand_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        (await fixture.Context.VehicleBrand.SingleAsync(brand => brand.Id == 1)).IsActive = false;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Models.CreateAsync(new CreateVehicleModelRequest
        {
            BrandId = 1, Name = "Air Blade"
        }));

        Assert.Equal("BRAND_8002", exception.ErrorCode.Code);
        Assert.Equal(2, await fixture.Context.VehicleModel.CountAsync());
    }

    [Fact]
    public async Task Create_variant_under_active_model()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 10, Name = "Standard", VehicleType = "Motorbike"
        });

        Assert.Equal(10, response.ModelId);
        Assert.Equal("Winner X", response.ModelName);
        Assert.Equal("Honda", response.BrandName);
        Assert.Equal("Motorbike", response.VehicleType);
        Assert.True(response.IsActive);
        Assert.Equal("Standard", (await fixture.Context.VehicleModelVariant.SingleAsync(variant => variant.Id == response.Id)).Name);
    }

    [Fact]
    public async Task Create_variant_normalizes_motorcycle_alias()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 10, Name = "Sport", VehicleType = "Motorcycle"
        });

        Assert.Equal("Motorbike", response.VehicleType);
    }

    [Fact]
    public async Task Create_variant_persists_optional_specification_and_existing_license()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 10,
            Name = "Sport Edition",
            VehicleType = "Motorbike",
            SeatCount = 2,
            BikeType = "Sport",
            EngineCapacity = "150cc",
            RequiredLicenseClassId = 7
        });

        Assert.Equal((byte)2, response.SeatCount);
        Assert.Equal("Sport", response.BikeType);
        Assert.Equal("150cc", response.EngineCapacity);
        Assert.Equal(7, response.RequiredLicenseClassId);
        Assert.Equal("A1", response.RequiredLicenseClassCode);
    }

    [Fact]
    public async Task Create_variant_with_missing_model_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 999, Name = "ABS", VehicleType = "Motorbike"
        }));

        Assert.Equal("MODEL_8101", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.VehicleModelVariant.ToListAsync());
    }

    [Fact]
    public async Task Create_variant_under_inactive_model_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();
        (await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 10)).IsActive = false;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 10, Name = "Sport", VehicleType = "Motorbike"
        }));

        Assert.Equal("MODEL_8102", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.VehicleModelVariant.ToListAsync());
    }

    [Fact]
    public async Task Create_variant_with_type_mismatching_brand_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 10, Name = "Car Type", VehicleType = "Car"
        }));

        Assert.Equal("MODEL_8101", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.VehicleModelVariant.ToListAsync());
    }

    [Fact]
    public async Task Create_variant_with_missing_license_class_is_rejected()
    {
        await using var fixture = new VehicleCatalogFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 10, Name = "Sport", VehicleType = "Motorbike", RequiredLicenseClassId = 999
        }));

        Assert.Equal("LICENSE_8301", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.VehicleModelVariant.ToListAsync());
    }

    [Fact]
    public async Task Create_variant_accepts_blank_vehicle_type_in_current_service()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Variants.CreateAsync(new CreateVehicleModelVariantRequest
        {
            ModelId = 10, Name = "No Type", VehicleType = " "
        });

        Assert.Equal(string.Empty, response.VehicleType);
        Assert.True(response.IsActive);
    }

    [Fact]
    public async Task Create_duplicate_model_name_under_same_brand_is_allowed_in_current_service()
    {
        await using var fixture = new VehicleCatalogFixture();

        var response = await fixture.Models.CreateAsync(new CreateVehicleModelRequest
        {
            BrandId = 1, Name = "Winner X"
        });

        Assert.Equal("Winner X", response.Name);
        Assert.Equal(1, response.BrandId);
        Assert.Equal(3, await fixture.Context.VehicleModel.CountAsync());
    }
}

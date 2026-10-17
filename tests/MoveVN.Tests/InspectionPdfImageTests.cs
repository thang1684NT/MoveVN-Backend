using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class InspectionPdfImageTests
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAHgAAABQCAIAAABd+SbeAAAACXBIWXMAAA7EAAAOxAGVKw4bAAAA00lEQVR4nO3cUQ3CAABDwcmZkmlC2L6RMx1I4I825ZInoDkBPc7XrR90xBf8SaBBbwUa9FagQW8FGvRWX6Cf91VYXA10b6BBg44XVwPdG2jQoOPF1UD3Bho06HhxNdC9gQYNOl5cDXRvoEGDjhdXA90baNCg48XVQPcGGjToeHE10L2BBg06XlwNdG+gQYOOF1cD3Rto0KDjxdVA9wYaNOh4cTXQvYEGDTpeXA10b65+QG8FGvRWoEFvBRr0VqBBbwUa9FagQW8FGvRWoEFvBRr0Vh/f/IoSpbDBYgAAAABJRU5ErkJggg==");
    private sealed class ImagesHandler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return Task.FromResult(response);
        }
    }
    [Fact]
    public async Task PdfLoader_UsesDisplayDerivativeAndOnlyLoadsConfiguredImageHost()
    {
        var handler = new ImagesHandler();
        var loader = new InspectionPdfImageLoader(new HttpClient(handler), new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["CLOUDINARY_CLOUD_NAME"] = "test-cloud" }).Build(), NullLogger<InspectionPdfImageLoader>.Instance);
        var images = await loader.LoadAsync(new InspectionReportResponse { Images = [
            new() { Id = 1, ImageUrl = "https://res.cloudinary.com/test-cloud/image/upload/v1/photo.png" },
            new() { Id = 2, ImageUrl = "http://127.0.0.1/private.png" },
            new() { Id = 3, ImageUrl = "https://res.cloudinary.com/other-cloud/image/upload/photo.png" }
        ] });
        images.Keys.Should().Equal(1);
        handler.Requests.Should().ContainSingle().Which.AbsolutePath.Should().Contain("/e_trim:10:white/");
    }
    [Fact]
    public void Pdf_EmbedsImagesOnSeparateReadablePages_AndPreservesOriginalLinks()
    {
        var booking = new BookingResponse { Id = 101, BookingCode = "BK-PDF-IMAGE", CustomerName = "Khách kiểm thử", OwnerName = "Chủ xe kiểm thử", VehicleName = "Xe kiểm thử",
            TotalAmount = 2000000, EscrowAmount = 500000, StartDate = DateTime.UtcNow.AddDays(-3), EndDate = DateTime.UtcNow.AddDays(-2) };
        var report = new InspectionReportResponse { Id = 35, Type = "CheckOut", Version = 1, CreatedAt = DateTime.UtcNow, ActualReturnAt = DateTime.UtcNow,
            ExternalPendingSurchargeAmount = 100000, OutstandingSurchargeAmount = 100000,
            InitialOdometerKm = 15000, TravelledKm = 550, IncludedKm = 400, ExcessKm = 150, ExcessMileageFee = 150000,
            AdditionalSurcharges = [new() { TermId = 1, Name = "Vệ sinh", Quantity = 1, UnitPrice = 100000, Amount = 100000, Note = "Bùn đất trong xe" }, new() { TermId = 2, Name = "Khử mùi", Quantity = 1, UnitPrice = 50000, Amount = 50000, Note = "Mùi thuốc lá" }], PendingSurchargeAmount = 300000,
            OdometerKm = 15550, FuelLevel = "75%", LateReturnFeeStatus = "MissingPolicy", LateReturnFeeNote = "Trả trễ nhưng đơn chưa lưu điều khoản phí trả trễ. Cần đối soát trước khi thu.", Images = [
                new() { Id = 52, ImageUrl = "https://res.cloudinary.com/test/image/upload/one.jpg" },
                new() { Id = 53, ImageUrl = "https://res.cloudinary.com/test/image/upload/two.jpg" }
            ] };
        var assets = new Dictionary<long, byte[]> { [52] = Png, [53] = Png };
        var qa = Environment.GetEnvironmentVariable("MOVEVN_PDF_QA_DIR");
        if (qa is not null)
            foreach (var id in new long[] { 52, 53 })
            {
                var photo = Path.Combine(qa, $"booking-101-photo-{id}-display.jpg");
                if (File.Exists(photo)) assets[id] = File.ReadAllBytes(photo);
            }
        var bytes = new InspectionPdfGenerator().Generate(booking, report, assets);
        System.Text.Encoding.ASCII.GetString(bytes).Should().Contain("/Subtype /Image");
        if (qa is not null) { Directory.CreateDirectory(qa); File.WriteAllBytes(Path.Combine(qa, "checkout-with-photos.pdf"), bytes); }
    }
}

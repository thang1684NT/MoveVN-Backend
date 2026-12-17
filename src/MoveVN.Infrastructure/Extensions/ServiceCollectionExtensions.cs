using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Chats.Interfaces;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Application.Modules.Ai.Interfaces;
using MoveVN.Application.Modules.DriverLicenses.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Locations.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.UserManagementAuditLog.Interfaces;
using MoveVN.Infrastructure.Identity;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Persistence.Mongo.Migrations;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Admin;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Chats;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using MoveVN.Infrastructure.Persistence.Repositories.SupportTickets;
using MoveVN.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Infrastructure.Persistence.Repositories.Contracts;

namespace MoveVN.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<MoveVN.Application.Modules.Notifications.Interfaces.IRemotePushRepository, RemotePushRepository>();
        services.AddScoped<MoveVN.Application.Modules.Notifications.Interfaces.IRemotePushSender, ExpoPushSender>();
        services.AddScoped<MoveVN.Application.Modules.AdminDashboard.IAdminDashboardRepository, MoveVN.Infrastructure.Persistence.Repositories.AdminDashboardRepository>();
        services.AddScoped<MoveVN.Application.Modules.AdminDashboard.IOperationsWorkspaceRepository, OperationsWorkspaceRepository>();
        services.AddScoped<MoveVN.Application.Modules.Owner.Interfaces.IOwnerDashboardRepository, OwnerDashboardRepository>();
        services.AddScoped<MoveVN.Application.Modules.Vehicles.Interfaces.IFavoriteVehicleRepository, FavoriteVehicleRepository>();
        services.AddScoped<MoveVN.Application.Modules.Notifications.Interfaces.INotificationLogRepository, MoveVN.Infrastructure.Persistence.Repositories.NotificationLogRepository>();
        services.AddScoped<MoveVN.Application.Modules.EmailAccounts.Interfaces.IEmailAccountService, EmailAccountService>();
        services.AddScoped<IEmailAccountResolver, EmailAccountResolver>();
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DefaultConnection is not configured.");
        connectionString = PostgresConnectionSettings.Normalize(connectionString);

        services.AddSingleton<OperationsChanges>();
        services.AddDbContext<AppDbContext>((provider, options) =>
            options.UseNpgsql(connectionString, npgsqlOptions =>
                npgsqlOptions.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
                .AddInterceptors(provider.GetRequiredService<OperationsChanges>()));
        services.AddMemoryCache();
        services.AddScoped<MoveVN.Application.Modules.ViolationReports.IViolationReportService, ViolationReportService>();
        services.AddScoped<MoveVN.Application.Modules.Reporting.Interfaces.IStatisticalReportService, StatisticalReportService>();
        services.AddScoped<MoveVN.Application.Modules.Owner.Analytics.IOwnerAnalyticsRepository, OwnerAnalyticsRepository>();
        services.AddScoped<MoveVN.Application.Modules.Owner.Analytics.IOwnerAnalyticsWorkbookWriter, OwnerAnalyticsWorkbookWriter>();
        services.AddScoped<MoveVN.Application.Modules.Owner.Calendar.IOwnerCalendarService, OwnerCalendarService>();
        services.AddScoped<MoveVN.Application.Modules.Reporting.Interfaces.IReportExplorerService, ReportExplorerService>();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddScoped<MoveVN.Application.Modules.SupportQuality.ISupportQualityService, Services.SupportQuality.SupportQualityService>();
        services.AddScoped<MoveVN.Application.Modules.SupportQuality.ISupportQualityTracker, Services.SupportQuality.SupportQualityTracker>();
        services.AddScoped<MoveVN.Application.Modules.SupportQuality.ISupportQualityProcessor, Services.SupportQuality.SupportQualityProcessor>();
        services.AddScoped<MoveVN.Application.Modules.ReportCenter.IReportCenterService, Services.ReportCenter.ReportCenterService>();
        services.AddScoped<MoveVN.Application.Modules.ReportCenter.IReportWorkbookBuilder, Services.ReportCenter.ReportWorkbookBuilder>();
        services.AddScoped<MoveVN.Application.Modules.ReportCenter.IReportCenterProcessor, Services.ReportCenter.ReportCenterProcessor>();
        services.AddScoped<MoveVN.Application.Modules.Reporting.Interfaces.IReportActivityReader, ReportActivityReader>();
        services.AddScoped<MoveVN.Application.Modules.Reporting.Interfaces.IReportVerificationService, ReportVerificationService>();
        services.AddScoped<IAdminUserStatisticsService, AdminUserStatisticsService>();
        services.AddScoped<IUserDailyActivityReader, UserDailyActivityReader>();

        services
            .AddIdentity<ApplicationUser, ApplicationRole>(options =>
            {
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredLength = 8;
                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped(typeof(IGenericRepository<>), typeof(Persistence.Repositories.GenericRepository<>));
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IVehicleAvailabilityAlertRepository, VehicleAvailabilityAlertRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IDriverLicenseVerificationRepository, DriverLicenseVerificationRepository>();
        services.AddScoped<ICustomerDriverLicenseRepository, CustomerDriverLicenseRepository>();
        services.AddScoped<DriverLicenseExpiryReminderService>();
        services.AddScoped<IVehicleCatalogRepository, VehicleCatalogRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IOtpCodeRepository, OtpCodeRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddSingleton<IEncryptionService, AesEncryptionService>();
        services.AddScoped<IPasswordHasherService, PasswordHasherService>();
        services.AddScoped<IOtpService, OtpService>();
        services.AddScoped<IImageDownloader, HttpImageDownloader>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        services.AddScoped<IUserManagementAuditLogService, UserManagementAuditLogService>();
        services.AddScoped<AuditExecutionContext>();
        services.AddScoped<AuditFeedReader>();
        services.AddScoped<IAuditEventStore, MongoAuditEventStore>();
        services.AddScoped<AuditOutboxDispatcher>();
        services.AddScoped<IAuditDeliveryMonitor, AuditDeliveryMonitor>();
        services.AddScoped<IAuditLogService, MongoAuditLogService>();
        services.AddScoped<IAuthActivityService, MongoAuthActivityService>();
        services.AddScoped<IAuditLogTargetResolver, AuditLogTargetResolver>();
        services.AddScoped<MoveVN.Application.Modules.Finance.Interfaces.IFinanceReadRepository, FinanceReadRepository>();
        services.AddScoped<IWithdrawalAuditLogService, WithdrawalAuditLogService>();
        services.AddScoped<MoveVN.Application.Modules.Contracts.Interfaces.IContractAuditLogService, ContractAuditLogService>();        services.AddScoped<IAuthActivityLogger, AuthActivityLogger>();
        services.AddScoped<SmtpEmailSender>();
        services.AddScoped<IEmailSender, QueuedEmailSender>();
        services.AddScoped<ISystemConfigService, SystemConfigService>();
        services.AddHttpClient("UpstashRedis", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(3);
        });
        services.AddScoped<ITokenSessionService, RedisTokenSessionService>();
        services.AddSingleton<IContractViewGrantService, RedisContractViewGrantService>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<DbInitializer>();

        services.AddSingleton<ICloudinaryService, CloudinaryService>();
        services.AddScoped<MoveVN.Application.Modules.Documents.Interfaces.IDocumentUploadTicketService, DocumentUploadTicketService>();
        services.AddScoped<MoveVN.Application.Modules.Documents.Interfaces.IDocumentImageStorage, CloudinaryDocumentImageStorage>();
        services.AddHttpClient("DocumentMedia", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(20);
                client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddSingleton<IRedisLockService, RedisLockService>();
        services.AddSingleton<IDynamicPricingCache, UpstashDynamicPricingCache>();
        services.AddSingleton<IDriverLicenseUploadAttemptLimiter, RedisDriverLicenseUploadAttemptLimiter>();
        services.AddSingleton<INationalIdUploadAttemptLimiter, RedisNationalIdUploadAttemptLimiter>();
        services.AddSingleton<IVehicleDocumentUploadAttemptLimiter, RedisVehicleDocumentUploadAttemptLimiter>();
        services.AddSingleton<IVehicleDocumentVerificationReceiptStore, RedisVehicleDocumentVerificationReceiptStore>();
        services.AddScoped<IFptAiService, FptAiService>();
        services.AddScoped<IPresenceService, RedisPresenceService>();
        services.AddScoped<IVehicleRegistrationVerificationService, VehicleRegistrationVerificationService>();
        services.AddScoped<IDriverLicenseVerificationClient, DriverLicenseVerificationClient>();
        services.AddScoped<INationalIdVerificationClient, NationalIdVerificationClient>();
        services.AddScoped<IAiVehicleSearchClient, AiVehicleSearchClient>();
        services.AddScoped<IAzureTranslatorClient, AzureTranslatorClient>();
        services.AddScoped<IDynamicPricingSuggestionClient, DynamicPricingSuggestionClient>();
        services.AddScoped<IVehicleVerificationLogQueryService, VehicleVerificationLogQueryService>();
        services.AddScoped<IVehicleVerificationLogService, VehicleVerificationLogService>();
        services.AddScoped<IDriverLicenseVerificationLogService, DriverLicenseVerificationLogService>();
        services.AddScoped<INationalIdVerificationLogService, NationalIdVerificationLogService>();
        services.AddScoped<IGoongPlaceService, GoongPlaceService>();
        services.AddScoped<IBookingRepository, BookingRepository>();
        services.AddScoped<ITrackingSessionRepository, TrackingSessionRepository>();
        services.AddSingleton<IGpsLivePositionStore, RedisGpsLiveStore>();
        // Provider cho map matching của playback: Geoapify khi có GEOAPIFY_API_KEY
        // (hoặc GpsTracking:SnapProvider=geoapify|osrm ép cụ thể), còn không thì OSRM.
        services.AddHttpClient<GeoapifyMapMatcher>(client =>
        {
            client.BaseAddress = new Uri("https://api.geoapify.com/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddHttpClient<OsrmMapMatcher>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            // OSRM demo trả 403 khi request không có User-Agent (HttpClient mặc định không gửi).
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MoveVN/1.0");
        });

        var geoapifyKey = configuration["GEOAPIFY_API_KEY"];
        var snapProvider = configuration["GpsTracking:SnapProvider"]?.Trim().ToLowerInvariant();
        var useGeoapify = snapProvider switch
        {
            "geoapify" => true,
            "osrm" => false,
            _ => !string.IsNullOrWhiteSpace(geoapifyKey),
        };
        if (useGeoapify)
        {
            services.AddScoped<IOsrmMapMatcher>(sp => sp.GetRequiredService<GeoapifyMapMatcher>());
        }
        else
        {
            services.AddScoped<IOsrmMapMatcher>(sp => sp.GetRequiredService<OsrmMapMatcher>());
        }
        services.AddScoped<IAdminUserActivityRepository, AdminUserActivityRepository>();
        services.AddScoped<IInspectionPdfGenerator, Services.InspectionPdfGenerator>();
        services.AddScoped<MoveVN.Application.Modules.Disputes.Interfaces.IDisputePdfGenerator, Services.DisputePdfGenerator>();
        services.AddHttpClient<IInspectionPdfImageLoader, Services.InspectionPdfImageLoader>(client => client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddScoped<IContractRepository, ContractRepository>();
        services.AddScoped<MoveVN.Application.Modules.Contracts.Interfaces.IExtensionRequestRepository, MoveVN.Infrastructure.Persistence.Repositories.Contracts.ExtensionRequestRepository>();
        services.AddScoped<MoveVN.Application.Modules.Contracts.Interfaces.IContractPdfGenerator, Services.ContractPdfGenerator>();
        services.AddScoped<ISupportTicketRepository, SupportTicketRepository>();
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantService, Services.Assistant.AssistantService>();
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantProcessor, Services.Assistant.AssistantProcessor>();
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantTools, Services.Assistant.AssistantTools>();
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantModelResolver, Services.Assistant.AssistantModelResolver>();
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantTicketGuard, Services.Assistant.AssistantTicketGuard>();
        services.AddScoped<Services.Assistant.HttpAssistantClient>();
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantAgentClient>(sp => sp.GetRequiredService<Services.Assistant.HttpAssistantClient>());
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAgentOrchestrator, Services.Assistant.AgentOrchestrator>();
        services.AddScoped<Services.Assistant.ConversationContextStore>();
        services.AddScoped<Services.Assistant.BookingDraftService>();
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantConversationStateReader>(sp =>
            sp.GetRequiredService<Services.Assistant.ConversationContextStore>());
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantDraftService>(sp =>
            sp.GetRequiredService<Services.Assistant.BookingDraftService>());
        services.AddScoped<Services.Assistant.ToolRegistry>();
        services.AddScoped<Services.Assistant.AssistantCaseMiner>();
        services.AddScoped<Services.Assistant.AssistantDocumentSession>();
        services.AddScoped<Services.Assistant.IAssistantSchemaReadiness, Services.Assistant.AssistantSchemaReadiness>();
        services.AddSingleton<Services.Assistant.AssistantOutboxPayloadProtector>();
        services.AddSingleton<Services.Assistant.AssistantCapacityCoordinator>();
        services.AddScoped<Services.Assistant.AssistantRolloutService>();
        services.AddScoped<Services.Assistant.AssistantAnswerCache>();
        services.AddScoped<Services.Assistant.AssistantCanaryGuard>();
        services.AddScoped<Services.Assistant.AssistantNluClient>();
        services.AddScoped<Services.Assistant.AssistantBusinessMutationStore>();
        services.AddScoped<Services.Assistant.BookingPreflightService>();
        services.AddSingleton<MongoAssistantDocuments>();
        services.AddSingleton<IAssistantDocuments>(sp => sp.GetRequiredService<MongoAssistantDocuments>());
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantAiClient>(sp =>
            sp.GetRequiredService<Services.Assistant.HttpAssistantClient>());
        services.AddScoped<MoveVN.Application.Modules.Assistant.IAssistantRetrievalClient, Services.Assistant.PythonAssistantRetrievalClient>();
        services.AddHttpClient("Assistant").ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IWalletRepository, WalletRepository>();
        services.AddScoped<IWithdrawalRepository, WithdrawalRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IAiSystemRepository, AiSystemRepository>();
        services.AddScoped<MoveVN.Application.Modules.Promotions.Interfaces.IPromotionRepository, MoveVN.Infrastructure.Persistence.Repositories.PromotionRepository>();
        services.AddScoped<MoveVN.Application.Modules.Promotions.Interfaces.IPromotionReportReader, MoveVN.Infrastructure.Persistence.Repositories.PromotionReportReader>();
        services.AddScoped<MoveVN.Application.Modules.Promotions.Interfaces.IOwnerPromotionParticipationRepository, MoveVN.Infrastructure.Persistence.Repositories.OwnerPromotionParticipationRepository>();
        services.AddScoped<MoveVN.Application.Modules.Promotions.Interfaces.ISponsorObligationRepository, MoveVN.Infrastructure.Persistence.Repositories.SponsorObligationRepository>();
        services.AddScoped<MoveVN.Application.Modules.Promotions.Interfaces.IFeeReceivableRepository, MoveVN.Infrastructure.Persistence.Repositories.FeeReceivableRepository>();
        services.AddScoped<MoveVN.Application.Modules.Promotions.Interfaces.ISponsorBudgetRepository, MoveVN.Infrastructure.Persistence.Repositories.SponsorBudgetRepository>();
        services.AddScoped<MoveVN.Application.Modules.VoucherClaims.Interfaces.IVoucherClaimRepository, MoveVN.Infrastructure.Persistence.Repositories.VoucherClaimRepository>();
        services.AddScoped<MoveVN.Application.Modules.Banners.Interfaces.IBannerRepository, MoveVN.Infrastructure.Persistence.Repositories.BannerRepository>();

        // PayOS Payment Gateway.
        // Lưu ý: KHÔNG để key PayOS trong appsettings*.json (kể cả chuỗi rỗng),
        // vì key JSON trùng tên theo nghĩa đen sẽ che mất biến môi trường khi lookup.
        // Chuỗi rỗng cũng coi như thiếu để env luôn thắng placeholder.
        static string PayOsValue(IConfiguration configuration, string configKey, string envName, string fallback = "")
        {
            var fromConfig = configuration[configKey];
            if (!string.IsNullOrWhiteSpace(fromConfig))
            {
                return fromConfig;
            }

            var fromEnv = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                return fromEnv;
            }

            return fallback;
        }

        services.Configure<PayOsSettings>(settings =>
        {
            settings.ClientId = PayOsValue(configuration, "PAYOS__ClientId", "PAYOS__ClientId");
            settings.ApiKey = PayOsValue(configuration, "PAYOS__ApiKey", "PAYOS__ApiKey");
            settings.ChecksumKey = PayOsValue(configuration, "PAYOS__ChecksumKey", "PAYOS__ChecksumKey");
            settings.ReturnUrl = PayOsValue(configuration, "PAYOS__ReturnUrl", "PAYOS__ReturnUrl", "http://localhost:5173/payment/result");
            settings.CancelUrl = PayOsValue(configuration, "PAYOS__CancelUrl", "PAYOS__CancelUrl", "http://localhost:5173/payment/cancel");

            // Payout keys (separate channel). KHÔNG fallback sang key thanh toán:
            // key thanh toán không dùng được cho kênh chi hộ (PayOS trả "API key không tồn tại").
            // Thiếu key chi hộ => PayOsService.IsPayoutConfigured = false => hệ thống chuyển
            // sang luồng chi trả thủ công (admin quét QR + nhập mã giao dịch).
            settings.PayoutClientId = PayOsValue(configuration, "PAYOS_PAYOUT__ClientId", "PAYOS_PAYOUT__ClientId");
            settings.PayoutApiKey = PayOsValue(configuration, "PAYOS_PAYOUT__ApiKey", "PAYOS_PAYOUT__ApiKey");
            settings.PayoutChecksumKey = PayOsValue(configuration, "PAYOS_PAYOUT__ChecksumKey", "PAYOS_PAYOUT__ChecksumKey");
        });
        services.AddScoped<IPayOsService, PayOsService>();
        services.AddScoped<IDisputeRepository, DisputeRepository>();
        services.AddScoped<ITrafficFineRepository, TrafficFineRepository>();

        var mongoConnection = configuration["MONGO_CONNECTION"];
        if (!string.IsNullOrWhiteSpace(mongoConnection))
        {
            services.Configure<MongoDbSettings>(settings =>
            {
                settings.ConnectionString = mongoConnection;
                settings.DatabaseName = configuration["MONGO_DATABASE"] ?? "movevn";
            });

            services.AddSingleton<MongoDbContext>();
            services.AddSingleton<MongoIndexInitializer>();
            services.AddSingleton<MongoMigrationRunner>();
            services.AddSingleton<IDynamicPricingAuditSink, DynamicPricingAuditSink>();
            services.AddScoped<ILoginSessionService, LoginSessionService>();
            services.AddScoped<IChatRepository, ChatRepository>();
            services.AddScoped<IChatImageStorage, ChatImageStorage>();
            services.AddHttpClient("ChatMedia", client => client.Timeout = TimeSpan.FromSeconds(30));
            services.AddScoped<IBroadcastNotificationLogService, BroadcastNotificationLogService>();
            services.AddScoped<IGpsPointLogService, MongoGpsPointLogService>();

            foreach (var migrationType in typeof(IMongoMigration).Assembly.GetTypes()
                .Where(type => typeof(IMongoMigration).IsAssignableFrom(type)
                    && type is { IsAbstract: false, IsInterface: false }))
            {
                services.AddSingleton(typeof(IMongoMigration), migrationType);
            }
        }
        else
        {
            services.AddSingleton<IDynamicPricingAuditSink, NoOpDynamicPricingAuditSink>();
            services.AddScoped<IGpsPointLogService, NoOpGpsPointLogService>();
        }

        return services;
    }
}

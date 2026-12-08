using MoveVN.Domain.Common;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using MongoDB.Bson;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Infrastructure.Persistence;

public class AppDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>
{
    private readonly MoveVN.Application.Common.Interfaces.IEncryptionService? _fieldEncryption;
    private readonly AuditExecutionContext? _auditContext;
    private readonly OperationsChanges? _operationsChanges;
    public AppDbContext(DbContextOptions<AppDbContext> options, AuditExecutionContext? auditContext = null, OperationsChanges? operationsChanges = null, MoveVN.Application.Common.Interfaces.IEncryptionService? encryption = null)
        : base(options)
    {
        _auditContext = auditContext;
        _fieldEncryption = encryption;
        _operationsChanges = operationsChanges;
    }

    public DbSet<Area> Area => Set<Area>();
    public DbSet<AssistantSyncEvent> AssistantSyncEvents => Set<AssistantSyncEvent>();
    public DbSet<AssistantBusinessLink> AssistantBusinessLinks => Set<AssistantBusinessLink>();
    public DbSet<AssistantNotification> AssistantNotifications => Set<AssistantNotification>();
    public DbSet<AssistantConfirmation> AssistantConfirmations => Set<AssistantConfirmation>();
    public DbSet<AssistantOperationReceipt> AssistantOperationReceipts => Set<AssistantOperationReceipt>();
    public DbSet<AiProvider> AiProviders => Set<AiProvider>();
    public DbSet<AiProviderKey> AiProviderKeys => Set<AiProviderKey>();
    public DbSet<AiModel> AiModels => Set<AiModel>();
    public DbSet<AiTask> AiTasks => Set<AiTask>();
    public DbSet<AiTaskConfig> AiTaskConfigs => Set<AiTaskConfig>();
    public DbSet<AiPromptTemplate> AiPromptTemplates => Set<AiPromptTemplate>();
    public DbSet<Banner> Banners => Set<Banner>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AuditOutboxEvent> AuditOutboxEvents => Set<AuditOutboxEvent>();
    public DbSet<CmsPage> CmsPages => Set<CmsPage>();
    public DbSet<CmsPageTranslation> CmsPageTranslations => Set<CmsPageTranslation>();
    public DbSet<CmsPolicyRevision> CmsPolicyRevisions => Set<CmsPolicyRevision>();
    public DbSet<CmsAsset> CmsAssets => Set<CmsAsset>();
    public DbSet<BlockedDate> BlockedDates => Set<BlockedDate>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<BookingPricingDetail> BookingPricingDetails => Set<BookingPricingDetail>();
    public DbSet<BookingSurcharge> BookingSurcharges => Set<BookingSurcharge>();
    public DbSet<BookingSurchargeTerm> BookingSurchargeTerms => Set<BookingSurchargeTerm>();
    public DbSet<BookingStatusHistory> BookingStatusHistory => Set<BookingStatusHistory>();
    public DbSet<CashbackRule> CashbackRules => Set<CashbackRule>();
    public DbSet<CheckInOutImage> CheckInOutImages => Set<CheckInOutImage>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<CustomerProfile> CustomerProfiles => Set<CustomerProfile>();
    public DbSet<CustomerDriverLicense> CustomerDriverLicenses => Set<CustomerDriverLicense>();
    public DbSet<Dispute> Disputes => Set<Dispute>();
    public DbSet<DisputeEvidenceSubmission> DisputeEvidenceSubmissions => Set<DisputeEvidenceSubmission>();
    public DbSet<DriverLicenseClass> DriverLicenseClasses => Set<DriverLicenseClass>();
    public DbSet<DriverLicenseClassCompatibility> DriverLicenseClassCompatibility => Set<DriverLicenseClassCompatibility>();
    public DbSet<EmailLog> EmailLogs => Set<EmailLog>();
    public DbSet<EmailAccount> EmailAccounts => Set<EmailAccount>();
    public DbSet<EmailRoutingRule> EmailRoutingRules => Set<EmailRoutingRule>();
    public DbSet<ExtensionRequest> ExtensionRequests => Set<ExtensionRequest>();
    public DbSet<FeatureFlag> FeatureFlags => Set<FeatureFlag>();
    public DbSet<FavoriteVehicle> FavoriteVehicles => Set<FavoriteVehicle>();
    public DbSet<VehicleAvailabilityAlert> VehicleAvailabilityAlerts => Set<VehicleAvailabilityAlert>();
    public DbSet<InspectionReport> InspectionReports => Set<InspectionReport>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<OwnerApplication> OwnerApplications => Set<OwnerApplication>();
    public DbSet<OwnerProfile> OwnerProfiles => Set<OwnerProfile>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<PlatformFeeRule> PlatformFeeRules => Set<PlatformFeeRule>();
    public DbSet<PricingRegion> PricingRegion => Set<PricingRegion>();
    public DbSet<PricingRule> PricingRules => Set<PricingRule>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<PromotionUsage> PromotionUsages => Set<PromotionUsage>();
    public DbSet<OwnerPromotionParticipation> OwnerPromotionParticipations => Set<OwnerPromotionParticipation>();
    public DbSet<SponsorObligation> SponsorObligations => Set<SponsorObligation>();
    public DbSet<BookingFeeReceivable> BookingFeeReceivables => Set<BookingFeeReceivable>();
    public DbSet<BookingFeeReceivablePayment> BookingFeeReceivablePayments => Set<BookingFeeReceivablePayment>();
    public DbSet<SponsorBudgetCounter> SponsorBudgetCounters => Set<SponsorBudgetCounter>();
    public DbSet<SponsorBudgetReservation> SponsorBudgetReservations => Set<SponsorBudgetReservation>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ViolationReport> ViolationReports => Set<ViolationReport>();
    public DbSet<ViolationReportEvent> ViolationReportEvents => Set<ViolationReportEvent>();
    public DbSet<ReportTemplate> ReportTemplates => Set<ReportTemplate>();
    public DbSet<ReportSchedule> ReportSchedules => Set<ReportSchedule>();
    public DbSet<ReportExportJob> ReportExportJobs => Set<ReportExportJob>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<ReviewReply> ReviewReplies => Set<ReviewReply>();
    public new DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<StaffProfile> StaffProfiles => Set<StaffProfile>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<SupportSlaPolicy> SupportSlaPolicies => Set<SupportSlaPolicy>();
    public DbSet<SupportSlaCycle> SupportSlaCycles => Set<SupportSlaCycle>();
    public DbSet<SupportTicketFeedback> SupportTicketFeedback => Set<SupportTicketFeedback>();
    public DbSet<SupportSlaReminder> SupportSlaReminders => Set<SupportSlaReminder>();
    public DbSet<SystemConfig> SystemConfig => Set<SystemConfig>();
    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    public DbSet<TrustScore> TrustScores => Set<TrustScore>();
    public new DbSet<User> Users => Set<User>();
    public new DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehicleBrand> VehicleBrand => Set<VehicleBrand>();
    public DbSet<VehicleDocument> VehicleDocuments => Set<VehicleDocument>();
    public DbSet<VehicleFeature> VehicleFeature => Set<VehicleFeature>();
    public DbSet<VehicleFeatureMapping> VehicleFeatureMapping => Set<VehicleFeatureMapping>();
    public DbSet<VehicleEmbedding> VehicleEmbeddings => Set<VehicleEmbedding>();
    public DbSet<VehicleImage> VehicleImages => Set<VehicleImage>();
    public DbSet<VehicleModel> VehicleModel => Set<VehicleModel>();
    public DbSet<VehicleModelVariant> VehicleModelVariant => Set<VehicleModelVariant>();
    public DbSet<VehicleModelPricing> VehicleModelPricing => Set<VehicleModelPricing>();
    public DbSet<VehiclePricing> VehiclePricing => Set<VehiclePricing>();
    public DbSet<VehicleSurchargePolicy> VehicleSurchargePolicies => Set<VehicleSurchargePolicy>();
    public DbSet<VerificationRequest> VerificationRequests => Set<VerificationRequest>();
    public DbSet<Wallet> Wallets { get; set; }
    public DbSet<WalletTransaction> WalletTransactions { get; set; }
    public DbSet<WithdrawalRequest> WithdrawalRequests { get; set; }
    public DbSet<VoucherClaim> VoucherClaims => Set<VoucherClaim>();
    public DbSet<TrackingSession> TrackingSessions => Set<TrackingSession>();
    public DbSet<TripSummary> TripSummaries => Set<TripSummary>();

    internal object? EncryptionModelIdentity => _fieldEncryption;
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, ProtectedModelCacheKeyFactory>();
        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<DocumentAssetMigration>().HasKey(x => x.SourceKey);
        builder.Entity<DocumentAssetMigration>().ToTable("DocumentAssetMigrations");
        if (_fieldEncryption is not null) SensitiveFieldMapping.Configure(builder, _fieldEncryption);

        builder.Entity<ExtensionRequest>().ToTable("extension_requests");
        builder.Entity<ExtensionRequest>().HasIndex(x => new { x.BookingId, x.Status });
        builder.Entity<ExtensionRequest>().Property(x => x.Note).HasMaxLength(500);
        builder.Entity<ExtensionRequest>().Property(x => x.RejectReason).HasMaxLength(500);
        builder.Entity<AssistantSyncEvent>().ToTable("assistant_sync_outbox");
        builder.Entity<AssistantSyncEvent>().HasIndex(x => new { x.ConversationId, x.Id });
        builder.Entity<AssistantBusinessLink>().ToTable("assistant_business_links");
        builder.Entity<AssistantBusinessLink>().HasKey(x => x.Key);
        builder.Entity<AssistantBusinessLink>().HasIndex(x => x.TicketId);


        builder.Entity<AssistantNotification>().ToTable("assistant_notifications");
        builder.Entity<AssistantNotification>().HasIndex(x => new { x.SentAt, x.AvailableAt });
        builder.Entity<AssistantConfirmation>().ToTable("assistant_confirmations");
        builder.Entity<AssistantConfirmation>().HasKey(x => x.TokenHash);
        builder.Entity<AssistantConfirmation>().HasIndex(x => new { x.UserId, x.CreatedAt });
        builder.Entity<CmsPolicyRevision>().ToTable("cms_policy_revisions");
        builder.Entity<CmsPolicyRevision>().HasKey(x => new { x.PageId, x.Version });
        builder.Entity<AssistantOperationReceipt>().ToTable("assistant_operation_receipts");
        builder.Entity<AssistantOperationReceipt>().HasKey(x => x.OperationId);
        builder.Entity<AssistantOperationReceipt>().HasIndex(x => new { x.ActorId, x.ConversationId, x.Kind, x.IdempotencyKey }).IsUnique();
        builder.Entity<AssistantOperationReceipt>().HasIndex(x => new { x.ConversationId, x.TurnSequence });
        builder.Entity<AssistantOperationReceipt>().HasIndex(x => new { x.Kind, x.Status, x.DeadlineAt });

        builder.Entity<Wallet>();
        builder.Entity<ReviewReply>().ToTable("ReviewReplies");
        builder.Entity<ReviewReply>().HasIndex(reply => reply.ReviewId).IsUnique();
        builder.Entity<ReviewReply>().Property(reply => reply.Comment).HasMaxLength(1000).IsRequired();
        builder.Entity<ReviewReply>().Property(reply => reply.Version).IsConcurrencyToken().HasDefaultValue(1);
        builder.Entity<ReviewReply>()
            .HasOne(reply => reply.Review)
            .WithOne(review => review.Reply)
            .HasForeignKey<ReviewReply>(reply => reply.ReviewId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ReviewReply>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(reply => reply.ReplierId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AiProvider>().ToTable("ai_providers");
        builder.Entity<AiProvider>().HasIndex(entity => entity.Code).IsUnique();
        builder.Entity<AiProvider>().Property(entity => entity.Code).HasMaxLength(50);
        builder.Entity<AiProvider>().Property(entity => entity.Name).HasMaxLength(100);
        builder.Entity<AiProviderKey>().ToTable("ai_provider_keys");
        builder.Entity<AiProviderKey>().HasIndex(entity => new { entity.ProviderId, entity.Name }).IsUnique();
        builder.Entity<AiProviderKey>().Property(entity => entity.Name).HasMaxLength(100);
        builder.Entity<AiProviderKey>().HasOne(entity => entity.Provider).WithMany().HasForeignKey(entity => entity.ProviderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<AiModel>().ToTable("ai_models");
        builder.Entity<AiModel>().HasIndex(entity => new { entity.ProviderId, entity.ModelCode }).IsUnique();
        builder.Entity<AiModel>().Property(entity => entity.ModelCode).HasMaxLength(150);
        builder.Entity<AiModel>().Property(entity => entity.DisplayName).HasMaxLength(150);
        builder.Entity<AiModel>().Property(entity => entity.ModelType).HasMaxLength(50);
        builder.Entity<AiModel>().HasOne(entity => entity.Provider).WithMany().HasForeignKey(entity => entity.ProviderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<AiTask>().ToTable("ai_tasks");
        builder.Entity<AiTask>().HasIndex(entity => entity.Code).IsUnique();
        builder.Entity<AiTask>().Property(entity => entity.Code).HasMaxLength(80);
        builder.Entity<AiTask>().Property(entity => entity.Name).HasMaxLength(150);
        builder.Entity<AiTask>().Property(entity => entity.TaskType).HasMaxLength(50);
        builder.Entity<AiPromptTemplate>().ToTable("ai_prompt_templates");
        builder.Entity<AiPromptTemplate>().HasIndex(entity => new { entity.TaskId, entity.Name, entity.Version }).IsUnique();
        builder.Entity<AiPromptTemplate>().HasOne(entity => entity.Task).WithMany().HasForeignKey(entity => entity.TaskId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<AiTaskConfig>().ToTable("ai_task_configs");
        builder.Entity<AiTaskConfig>().HasIndex(entity => new { entity.TaskId, entity.IsActive, entity.Priority });
        builder.Entity<AiTaskConfig>().Property(entity => entity.Temperature).HasPrecision(5, 2);
        builder.Entity<AiTaskConfig>().Property(entity => entity.TopP).HasPrecision(5, 2);
        builder.Entity<AiTaskConfig>().Property(entity => entity.ResponseFormat).HasMaxLength(50);
        builder.Entity<AiTaskConfig>().HasOne(entity => entity.Task).WithMany().HasForeignKey(entity => entity.TaskId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<AiTaskConfig>().HasOne(entity => entity.Provider).WithMany().HasForeignKey(entity => entity.ProviderId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AiTaskConfig>().HasOne(entity => entity.Model).WithMany().HasForeignKey(entity => entity.ModelId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AiTaskConfig>().HasOne(entity => entity.ProviderKey).WithMany().HasForeignKey(entity => entity.ProviderKeyId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<AiTaskConfig>().HasOne(entity => entity.PromptTemplate).WithMany().HasForeignKey(entity => entity.PromptTemplateId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<WalletTransaction>().HasIndex(entity => entity.IdempotencyKey).IsUnique();
        builder.Entity<Notification>().HasIndex(notification => new { notification.EmailQueuePending, notification.Id })
            .HasFilter("email_queue_pending = TRUE");
        builder.Entity<Notification>()
            .HasIndex(entity => new { entity.UserId, entity.DeduplicationKey })
            .IsUnique()
            .HasFilter("deduplication_key IS NOT NULL");
        builder.Entity<TrackingSession>().HasIndex(entity => entity.BookingId).IsUnique();
        builder.Entity<TrackingSession>().HasIndex(entity => new { entity.State, entity.LastSeenAt });
        builder.Entity<TripSummary>().HasIndex(entity => entity.BookingId).IsUnique();
        builder.Entity<SystemConfig>().HasIndex(entity => entity.ConfigKey).IsUnique();
        builder.Entity<RefreshToken>()
            .HasIndex(entity => entity.AccessTokenJti)
            .HasFilter("access_token_jti IS NOT NULL");
        builder.Entity<Booking>().Property(entity => entity.EscrowStatus).HasDefaultValue("None");
        builder.Entity<Booking>().HasIndex(entity => new { entity.Status, entity.PaymentDueAt });
        builder.Entity<Booking>().HasIndex(entity => new { entity.VehicleId, entity.StartDate, entity.EndDate, entity.Status });
        if (Database.IsNpgsql())
        {
            builder.Entity<Booking>().Property<DateTime?>("GuardStartAt").HasColumnName("guard_start_at");
            builder.Entity<Booking>().Property<DateTime?>("GuardUntilAt").HasColumnName("guard_until_at");
            builder.Entity<Booking>().Property<NpgsqlTypes.NpgsqlRange<DateTime>>("GuardedPeriod")
                .HasColumnName("guarded_period").HasColumnType("tstzrange")
                .HasComputedColumnSql("tstzrange(guard_start_at, guard_until_at, '[)')", stored: true);
        }
        builder.Entity<BookingPricingDetail>().ToTable("BookingPricingDetails");
        builder.Entity<BookingPricingDetail>().HasIndex(entity => new { entity.BookingId, entity.RentalDate }).IsUnique();
        builder.Entity<BookingPricingDetail>().Property(entity => entity.AppliedRuleNames).HasColumnType("jsonb");
        builder.Entity<BookingPricingDetail>()
            .HasOne(entity => entity.Booking)
            .WithMany(booking => booking.PricingDetails)
            .HasForeignKey(entity => entity.BookingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<VehicleSurchargePolicy>().ToTable("vehicle_surcharge_policies");
        builder.Entity<VehicleSurchargePolicy>().HasIndex(entity => new { entity.VehicleId, entity.IsActive });
        builder.Entity<VehicleSurchargePolicy>()
            .HasOne(entity => entity.Vehicle)
            .WithMany(vehicle => vehicle.SurchargePolicies)
            .HasForeignKey(entity => entity.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<BookingSurchargeTerm>().ToTable("booking_surcharge_terms");
        builder.Entity<BookingSurchargeTerm>().HasIndex(entity => entity.BookingId);
        builder.Entity<BookingSurchargeTerm>().HasIndex(entity => entity.VehicleId);
        builder.Entity<BookingSurchargeTerm>()
            .HasOne(entity => entity.Booking)
            .WithMany()
            .HasForeignKey(entity => entity.BookingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<BookingSurchargeTerm>()
            .HasOne(entity => entity.Vehicle)
            .WithMany()
            .HasForeignKey(entity => entity.VehicleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<BookingSurchargeTerm>()
            .HasOne(entity => entity.VehicleSurchargePolicy)
            .WithMany()
            .HasForeignKey(entity => entity.VehicleSurchargePolicyId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Contract>().ToTable("Contracts");
        builder.Entity<Contract>().HasIndex(entity => new { entity.ContractNumber, entity.Version }).IsUnique();
        builder.Entity<Contract>().HasIndex(entity => new { entity.BookingId, entity.Id });
        builder.Entity<Contract>().HasIndex(entity => new { entity.BookingId, entity.Status });
        builder.Entity<Contract>().Property(entity => entity.DataSnapshotJson).HasColumnType("text");
        builder.Entity<Contract>()
            .HasOne<Booking>()
            .WithMany()
            .HasForeignKey(entity => entity.BookingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Contract>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(entity => entity.OwnerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Contract>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(entity => entity.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<BookingSurcharge>().ToTable("booking_surcharges");
        builder.Entity<BookingSurcharge>().HasIndex(entity => entity.BookingId);
        builder.Entity<BookingSurcharge>().HasIndex(entity => new { entity.BookingId, entity.Status });
        builder.Entity<BookingSurcharge>().Property(entity => entity.EvidenceImageUrlsJson).HasColumnType("jsonb");
        builder.Entity<BookingSurcharge>()
            .HasOne(entity => entity.Booking)
            .WithMany()
            .HasForeignKey(entity => entity.BookingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<BookingSurcharge>()
            .HasOne(entity => entity.BookingSurchargeTerm)
            .WithMany()
            .HasForeignKey(entity => entity.BookingSurchargeTermId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<EmailAccount>().ToTable("EmailAccounts");
        builder.Entity<EmailAccount>().HasIndex(entity => entity.Code).IsUnique();
        builder.Entity<EmailAccount>().Property(entity => entity.Code).HasMaxLength(50);
        builder.Entity<EmailAccount>().Property(entity => entity.DisplayName).HasMaxLength(150);
        builder.Entity<EmailAccount>().Property(entity => entity.FromEmail).HasMaxLength(320);
        builder.Entity<EmailAccount>().Property(entity => entity.FromName).HasMaxLength(200);
        builder.Entity<EmailAccount>().Property(entity => entity.ReplyToEmail).HasMaxLength(320);
        builder.Entity<EmailAccount>().Property(entity => entity.SmtpHost).HasMaxLength(255);
        builder.Entity<EmailAccount>().Property(entity => entity.SmtpUsername).HasMaxLength(320);
        builder.Entity<EmailAccount>().Property(entity => entity.SmtpPasswordEncrypted).HasColumnType("text");
        builder.Entity<EmailAccount>().Property(entity => entity.LastTestResult).HasMaxLength(500);
        builder.Entity<EmailRoutingRule>().ToTable("EmailRoutingRules");
        builder.Entity<EmailRoutingRule>().HasIndex(entity => entity.EmailType).IsUnique();
        builder.Entity<EmailRoutingRule>().Property(entity => entity.EmailType).HasMaxLength(50);
        builder.Entity<EmailRoutingRule>()
            .HasOne(entity => entity.PrimaryEmailAccount)
            .WithMany()
            .HasForeignKey(entity => entity.PrimaryEmailAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<EmailRoutingRule>()
            .HasOne(entity => entity.FallbackEmailAccount)
            .WithMany()
            .HasForeignKey(entity => entity.FallbackEmailAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<EmailLog>().HasIndex(entity => new { entity.Status, entity.NextAttemptAt });
        builder.Entity<EmailLog>().HasIndex(entity => entity.NotificationId)
            .IsUnique().HasFilter("notification_id IS NOT NULL");
        builder.Entity<EmailLog>().HasIndex(entity => entity.EmailAccountId);
        builder.Entity<EmailLog>()
            .HasOne(entity => entity.EmailAccount)
            .WithMany()
            .HasForeignKey(entity => entity.EmailAccountId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<EmailLog>().Property(entity => entity.EmailType).HasMaxLength(50);
        builder.Entity<EmailLog>().Property(entity => entity.RecipientEmail).HasMaxLength(320);
        builder.Entity<EmailLog>().Property(entity => entity.RecipientName).HasMaxLength(200);
        builder.Entity<EmailLog>().Property(entity => entity.Subject).HasMaxLength(250);
        builder.Entity<EmailLog>().Property(entity => entity.Status).HasMaxLength(20);
        builder.Entity<EmailLog>().Property(entity => entity.PayloadJson).HasColumnType("text");
        builder.Entity<EmailLog>().Property(entity => entity.ContentPreview).HasColumnType("text");
        builder.Entity<EmailLog>().Property(entity => entity.LastError).HasColumnType("text");
        builder.Entity<FavoriteVehicle>().ToTable("FavoriteVehicles");
        builder.Entity<FavoriteVehicle>().HasIndex(entity => new { entity.CustomerId, entity.VehicleId }).IsUnique();
        builder.Entity<FavoriteVehicle>().HasIndex(entity => entity.VehicleId);
        builder.Entity<FavoriteVehicle>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(entity => entity.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<FavoriteVehicle>()
            .HasOne<Vehicle>()
            .WithMany()
            .HasForeignKey(entity => entity.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Wallet>().Property(w => w.Version).IsConcurrencyToken();
        builder.Entity<AuditOutboxEvent>().ToTable("AuditOutboxEvents");
        builder.Entity<AuditOutboxEvent>().HasIndex(e => new { e.DeliveredAt, e.NextAttemptAt, e.Id });
        builder.Entity<AuditOutboxEvent>().HasIndex(e => e.LegacyAuditId).IsUnique().HasFilter("legacy_audit_id IS NOT NULL");
        builder.Entity<SupportTicket>().HasOne<Booking>().WithMany().HasForeignKey(t => t.BookingId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupportTicket>().HasIndex(t => new { t.BookingId, t.UserId }).IsUnique()
            .HasDatabaseName("IX_SupportTickets_active_booking_user")
            .HasFilter("booking_id IS NOT NULL AND status IN ('Open', 'InProgress')");
        builder.Entity<InspectionReport>().Property(r => r.Version).IsConcurrencyToken().HasDefaultValue(1);
        builder.Entity<Dispute>().Property(d => d.UpdatedAt).IsConcurrencyToken();
        builder.Entity<TrafficFineCase>().ToTable("TrafficFineCases");
        builder.Entity<TrafficFineCase>().Property(f => f.Version).IsConcurrencyToken().HasDefaultValue(1);
        builder.Entity<TrafficFineCase>().Property(f => f.NoticeKey).HasMaxLength(64);
        builder.Entity<TrafficFineCase>().Property(f => f.Amount).HasPrecision(18, 0);
        builder.Entity<TrafficFineCase>().HasIndex(f => f.DisputeId).IsUnique();
        builder.Entity<TrafficFineCase>().HasIndex(f => f.NoticeKey).IsUnique().HasDatabaseName("UX_TrafficFineCases_NoticeKey").HasFilter("status <> 'Rejected'");
        builder.Entity<TrafficFineCase>().HasOne<Dispute>().WithMany().HasForeignKey(f => f.DisputeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<TrafficFinePaymentProof>().ToTable("TrafficFinePaymentProofs");
        builder.Entity<TrafficFinePaymentProof>().Property(p => p.Amount).HasPrecision(18, 0);
        builder.Entity<TrafficFineCase>().HasMany(f => f.PaymentProofs).WithOne().HasForeignKey(p => p.TrafficFineCaseId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<InspectionReportRevision>().HasIndex(r => new { r.InspectionReportId, r.Version }).IsUnique();
        builder.Entity<InspectionReportRevision>().HasOne<InspectionReport>().WithMany()
            .HasForeignKey(r => r.InspectionReportId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Booking>().Property(b => b.Revision).IsConcurrencyToken();
        builder.Entity<Payment>().Property(p => p.Revision).IsConcurrencyToken();
        // OrderCode là khoá tra cứu duy nhất phía PayOS; unique index chặn 2 payment
        // trùng mã khi sinh song song (NULL vẫn cho phép nhiều dòng cho payment nội bộ).
        builder.Entity<Payment>().HasIndex(p => p.OrderCode).IsUnique();
        builder.Entity<Payment>().HasIndex(p => p.IdempotencyKey).IsUnique()
            .HasFilter("idempotency_key LIKE 'assistant:%'");
        builder.Entity<Contract>().Property(c => c.Revision).IsConcurrencyToken();
        builder.Entity<WithdrawalRequest>().Property(w => w.Version).IsConcurrencyToken();
        builder.Entity<WithdrawalRequest>()
            .HasIndex(w => w.UserId)
            .IsUnique()
            .HasFilter("status IN ('Pending','Approved','NeedsManualReview')");
        builder.Entity<VoucherClaim>(entity =>
        {
            entity.HasIndex(vc => new { vc.CustomerId, vc.PromotionId }).IsUnique();
            entity.ToTable("voucher_claims", table => table.HasCheckConstraint(
                "ck_voucher_claim_snapshot_complete",
                "is_legacy_claim OR (snapshot_discount_type IS NOT NULL AND snapshot_discount_value IS NOT NULL AND snapshot_vehicle_type IS NOT NULL AND snapshot_who_bears IS NOT NULL AND snapshot_start_at IS NOT NULL AND snapshot_approval_status IS NOT NULL AND snapshot_is_active IS NOT NULL AND (snapshot_who_bears <> 'Shared' OR snapshot_owner_bears_percent IS NOT NULL))"));
            entity.Property(vc => vc.SnapshotDiscountType).HasMaxLength(32).HasColumnName("snapshot_discount_type");
            entity.Property(vc => vc.SnapshotDiscountValue).HasPrecision(18, 2).HasColumnName("snapshot_discount_value");
            entity.Property(vc => vc.SnapshotMaxDiscountAmount).HasPrecision(18, 2).HasColumnName("snapshot_max_discount_amount");
            entity.Property(vc => vc.SnapshotVehicleType).HasMaxLength(32).HasColumnName("snapshot_vehicle_type");
            entity.Property(vc => vc.SnapshotWhoBears).HasMaxLength(32).HasColumnName("snapshot_who_bears");
            entity.Property(vc => vc.SnapshotOwnerBearsPercent).HasPrecision(18, 2).HasColumnName("snapshot_owner_bears_percent");
            entity.Property(vc => vc.SnapshotMinOrderAmount).HasPrecision(18, 2).HasColumnName("snapshot_min_order_amount");
            entity.Property(vc => vc.SnapshotStartAt).HasColumnName("snapshot_start_at");
            entity.Property(vc => vc.SnapshotEndAt).HasColumnName("snapshot_end_at");
            entity.Property(vc => vc.SnapshotApprovalStatus).HasMaxLength(32).HasColumnName("snapshot_approval_status");
            entity.Property(vc => vc.SnapshotIsActive).HasColumnName("snapshot_is_active");
            entity.Property(vc => vc.SnapshotOwnerId).HasColumnName("snapshot_owner_id");
            entity.Property(vc => vc.SnapshotCreatedByUserId).HasColumnName("snapshot_created_by_user_id");
            entity.Property(vc => vc.IsLegacyClaim).HasDefaultValue(false).HasColumnName("is_legacy_claim");
        });
        // Promotion usage rows are kept forever for reconciliation. Release only
        // flips IsReleased and returns quota; rows are never deleted.
        builder.Entity<PromotionUsage>().Property(u => u.ReleaseReason).HasMaxLength(200);
        builder.Entity<PromotionUsage>().Property(u => u.WhoBears).HasMaxLength(16);
        builder.Entity<PromotionUsage>().HasIndex(u => new { u.BookingId, u.IsReleased });
        builder.Entity<PromotionUsage>().HasIndex(u => new { u.PromotionId, u.UserId });
        // Owner opt-in for Admin-published global campaigns. Absence of a row means
        // "Pending"; the unique pair is the concurrency/duplicate guard.
        builder.Entity<OwnerPromotionParticipation>().ToTable("OwnerPromotionParticipations");
        builder.Entity<OwnerPromotionParticipation>()
            .HasOne<Promotion>()
            .WithMany()
            .HasForeignKey(p => p.PromotionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<OwnerPromotionParticipation>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(p => p.OwnerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<OwnerPromotionParticipation>()
            .HasIndex(p => new { p.PromotionId, p.OwnerId })
            .IsUnique();
        builder.Entity<OwnerPromotionParticipation>()
            .HasIndex(p => new { p.OwnerId, p.Status });
        builder.Entity<OwnerPromotionParticipation>()
            .Property(p => p.Status)
            .HasMaxLength(16);
        builder.Entity<OwnerPromotionParticipation>()
            .Property(p => p.Version)
            .IsConcurrencyToken();
        // Sponsor obligations: loose references (no FK) on purpose — BookingId/PromotionId
        // are audit links, and cascade semantics await the approved D5 wiring decision.
        // Per-booking uniqueness is NOT enforced: multi-promo policy is undecided.
        builder.Entity<SponsorObligation>().ToTable("sponsor_obligations");
        builder.Entity<SponsorObligation>().HasIndex(o => o.IdempotencyKey).IsUnique();
        builder.Entity<SponsorObligation>().HasIndex(o => new { o.BookingId, o.Status });
        builder.Entity<SponsorObligation>().Property(o => o.SponsorType).HasMaxLength(16);
        builder.Entity<SponsorObligation>().Property(o => o.Status).HasMaxLength(32);
        builder.Entity<SponsorObligation>().Property(o => o.IdempotencyKey).HasMaxLength(128);
        builder.Entity<SponsorObligation>().Property(o => o.DiscountAmount).HasPrecision(18, 0);
        builder.Entity<SponsorObligation>().Property(o => o.OwnerShare).HasPrecision(18, 0);
        builder.Entity<SponsorObligation>().Property(o => o.ObligatedAmount).HasPrecision(18, 0);
        builder.Entity<SponsorObligation>().Property(o => o.EligibleAmount).HasPrecision(18, 0);
        builder.Entity<SponsorObligation>().Property(o => o.PaidAmount).HasPrecision(18, 0);
        builder.Entity<SponsorObligation>().Property(o => o.CancelledAmount).HasPrecision(18, 0);
        // Fee receivables: platform-fee shortfall owed by the OWNER (D3-A).
        // Loose BookingId/OwnerId links (no FK) like sponsor_obligations; one
        // receivable per booking enforced by a UNIQUE BookingId.
        builder.Entity<BookingFeeReceivable>().ToTable("booking_fee_receivables");
        builder.Entity<BookingFeeReceivable>().HasIndex(r => r.BookingId).IsUnique();
        builder.Entity<BookingFeeReceivable>().HasIndex(r => r.IdempotencyKey).IsUnique();
        builder.Entity<BookingFeeReceivable>().HasIndex(r => new { r.OwnerId, r.Status });
        builder.Entity<BookingFeeReceivable>().Property(r => r.Status).HasMaxLength(32);
        builder.Entity<BookingFeeReceivable>().Property(r => r.IdempotencyKey).HasMaxLength(128);
        builder.Entity<BookingFeeReceivable>().Property(r => r.AmountDue).HasPrecision(18, 0);
        builder.Entity<BookingFeeReceivable>().Property(r => r.AmountCollected).HasPrecision(18, 0);
        builder.Entity<BookingFeeReceivable>().Property(r => r.AmountOutstanding).HasPrecision(18, 0);

        builder.Entity<BookingFeeReceivablePayment>().ToTable("booking_fee_receivable_payments");
        builder.Entity<BookingFeeReceivablePayment>().HasIndex(p => p.IdempotencyKey).IsUnique();
        builder.Entity<BookingFeeReceivablePayment>().HasIndex(p => p.FeeReceivableId);
        builder.Entity<BookingFeeReceivablePayment>().Property(p => p.Method).HasMaxLength(32);
        builder.Entity<BookingFeeReceivablePayment>().Property(p => p.IdempotencyKey).HasMaxLength(128);
        builder.Entity<BookingFeeReceivablePayment>().Property(p => p.Amount).HasPrecision(18, 0);
        // Atomic sponsor budget ledger (P1). Counter is one row per period and is
        // updated with a conditional UPDATE (row lock) so concurrent bookings cannot
        // overshoot the budget; reservations record each Held/Committed/Released unit.
        builder.Entity<SponsorBudgetCounter>().ToTable("sponsor_budget_counters");
        builder.Entity<SponsorBudgetCounter>().HasKey(c => c.PeriodKey);
        builder.Entity<SponsorBudgetCounter>().Property(c => c.PeriodKey).HasMaxLength(32);
        builder.Entity<SponsorBudgetCounter>().Property(c => c.BudgetTotal).HasPrecision(18, 0);
        builder.Entity<SponsorBudgetCounter>().Property(c => c.Committed).HasPrecision(18, 0);
        builder.Entity<SponsorBudgetReservation>().ToTable("sponsor_budget_reservations");
        builder.Entity<SponsorBudgetReservation>().HasIndex(r => r.IdempotencyKey).IsUnique();
        builder.Entity<SponsorBudgetReservation>().HasIndex(r => r.PeriodKey);
        builder.Entity<SponsorBudgetReservation>().HasIndex(r => new { r.BookingId, r.Status });
        builder.Entity<SponsorBudgetReservation>().Property(r => r.PeriodKey).HasMaxLength(32);
        builder.Entity<SponsorBudgetReservation>().Property(r => r.Status).HasMaxLength(16);
        builder.Entity<SponsorBudgetReservation>().Property(r => r.IdempotencyKey).HasMaxLength(128);
        builder.Entity<SponsorBudgetReservation>().Property(r => r.Amount).HasPrecision(18, 0);
        builder.Entity<SponsorBudgetReservation>().Property(r => r.BudgetTotal).HasPrecision(18, 0);
        builder.Entity<Banner>().HasIndex(b => new { b.IsActive, b.StartAt, b.EndAt, b.DisplayOrder });
        builder.Entity<Banner>().Property(b => b.ClickAction).HasDefaultValue("Link");
        builder.Entity<Banner>().Property(b => b.PopupCtaLabel).HasDefaultValue("Nhận voucher");
        builder.Entity<CmsPage>().HasIndex(entity => entity.Slug).IsUnique();
        builder.Entity<CmsPage>().Property(entity => entity.Version).IsConcurrencyToken();
        builder.Entity<CmsPage>().Property(entity => entity.ContentType).HasMaxLength(20);
        builder.Entity<CmsPage>().Property(entity => entity.Category).HasMaxLength(50);
        builder.Entity<CmsPage>().Property(entity => entity.Status).HasMaxLength(20).HasDefaultValue(CmsPageStatus.Published);
        builder.Entity<CmsPage>().Property(entity => entity.DisplayOrder).HasDefaultValue(0);
        builder.Entity<CmsAsset>()
            .HasOne(asset => asset.CmsPage)
            .WithMany(page => page.Assets)
            .HasForeignKey(asset => asset.CmsPageId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CmsAsset>().HasIndex(asset => asset.PublicId).IsUnique();
        builder.Entity<CmsAsset>().HasIndex(asset => asset.CmsPageId);
        builder.Entity<CmsAsset>().HasIndex(asset => asset.Status);
        builder.Entity<CmsAsset>().Property(asset => asset.Kind).HasMaxLength(16);
        builder.Entity<CmsAsset>().Property(asset => asset.Status).HasMaxLength(16).HasDefaultValue(CmsAssetStatus.Active);
        builder.Entity<CmsPageTranslation>()
            .HasOne(translation => translation.Page)
            .WithMany()
            .HasForeignKey(translation => translation.PageId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CmsPageTranslation>().HasIndex(translation => new { translation.PageId, translation.Locale }).IsUnique();
        builder.Entity<CmsPageTranslation>().Property(translation => translation.Locale).HasMaxLength(8);
        builder.Entity<CmsPageTranslation>().Property(translation => translation.Title).HasMaxLength(500);
        builder.Entity<CmsPageTranslation>().Property(translation => translation.Version).HasDefaultValue(1);
        builder.Entity<DriverLicenseClass>().HasIndex(entity => entity.Code).IsUnique();
        builder.Entity<VehicleBrand>().HasIndex(entity => new { entity.Name, entity.VehicleType }).IsUnique();
        builder.Entity<DriverLicenseClassCompatibility>().HasKey(entity => new { entity.LicenseClassId, entity.AllowedRequiredLicenseClassId });
        builder.Entity<DriverLicenseClassCompatibility>()
            .HasOne<DriverLicenseClass>()
            .WithMany()
            .HasForeignKey(entity => entity.LicenseClassId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DriverLicenseClassCompatibility>()
            .HasOne<DriverLicenseClass>()
            .WithMany()
            .HasForeignKey(entity => entity.AllowedRequiredLicenseClassId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<RolePermission>().HasKey(entity => new { entity.RoleId, entity.PermissionId });
        builder.Entity<VehicleFeatureMapping>().HasKey(entity => new { entity.VehicleId, entity.FeatureId });
        builder.Entity<PricingRegion>().HasIndex(entity => entity.Code).IsUnique();
        builder.Entity<Area>().HasIndex(entity => new { entity.Province, entity.District }).IsUnique();
        builder.Entity<VehicleModelPricing>().HasIndex(entity => entity.ModelId).IsUnique();
        builder.Entity<VehicleModelPricing>()
            .HasOne(x => x.Model)
            .WithMany()
            .HasForeignKey(x => x.ModelId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PricingRule>()
            .HasOne(x => x.Brand)
            .WithMany()
            .HasForeignKey(x => x.BrandId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<PricingRule>().HasIndex(entity => new { entity.StartDate, entity.EndDate, entity.IsActive, entity.PricingRegionId });
        builder.Entity<PricingRule>()
            .HasOne(x => x.Model)
            .WithMany()
            .HasForeignKey(x => x.ModelId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<PricingRule>()
            .HasOne(x => x.PricingRegion)
            .WithMany()
            .HasForeignKey(x => x.PricingRegionId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<VehicleModelVariant>().HasIndex(entity => new { entity.ModelId, entity.Name });
        builder.Entity<VehicleModelVariant>()
            .HasOne<VehicleModel>()
            .WithMany()
            .HasForeignKey(entity => entity.ModelId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Vehicle>()
            .HasOne(v => v.Brand)
            .WithMany()
            .HasForeignKey(v => v.BrandId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Vehicle>()
            .HasOne(v => v.Model)
            .WithMany()
            .HasForeignKey(v => v.ModelId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Vehicle>()
            .HasOne(v => v.Variant)
            .WithMany()
            .HasForeignKey(v => v.VariantId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Vehicle>()
            .HasOne(v => v.Area)
            .WithMany()
            .HasForeignKey(v => v.AreaId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Vehicle>().HasIndex(v => v.BrandId);
        builder.Entity<Vehicle>().HasIndex(v => v.ModelId);
        builder.Entity<Vehicle>().HasIndex(v => v.VariantId);
        builder.Entity<Vehicle>().HasIndex(v => v.AreaId);
        builder.Entity<Vehicle>().HasIndex(v => v.OwnerId);
        builder.Entity<Vehicle>().HasIndex(v => new { v.Latitude, v.Longitude });
        builder.Entity<Vehicle>().HasIndex(v => new { v.AreaId, v.VehicleType, v.Status });
        builder.Entity<VehicleImage>().HasIndex(img => img.VehicleId);
        builder.Entity<VehiclePricing>().HasIndex(p => p.VehicleId).IsUnique();
        builder.Entity<Vehicle>().Property(entity => entity.DepositPercent).HasDefaultValue(0);
        builder.Entity<Vehicle>().HasIndex(entity => new { entity.OwnerId, entity.Status, entity.VehicleType });
        builder.Entity<VehicleEmbedding>().ToTable("vehicle_embeddings");
        builder.Entity<VehicleEmbedding>().HasIndex(entity => new { entity.VehicleId, entity.EmbeddingModel }).IsUnique();
        builder.Entity<VehicleEmbedding>().HasIndex(entity => entity.VehicleId);
        builder.Entity<VehicleEmbedding>().Property(entity => entity.Embedding).HasColumnType("vector(768)");
        builder.Entity<VehicleEmbedding>().Property(entity => entity.CreatedAt).HasDefaultValueSql("NOW()");
        builder.Entity<VehicleEmbedding>().Property(entity => entity.UpdatedAt).HasDefaultValueSql("NOW()");
        builder.Entity<VehicleEmbedding>()
            .HasOne(entity => entity.Vehicle)
            .WithMany()
            .HasForeignKey(entity => entity.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Dispute>().Property(entity => entity.PlatformSettledAmount).HasDefaultValue(0);
        builder.Entity<Dispute>().Property(entity => entity.CompensationTotalAmount).HasPrecision(18, 0);
        builder.Entity<Dispute>().Property(entity => entity.CustomerResponsibilityPercent).HasPrecision(5, 2);
        builder.Entity<Dispute>().Property(entity => entity.OwnerResponsibilityPercent).HasPrecision(5, 2);
        builder.Entity<Dispute>().Property(entity => entity.SettlementMethod).HasDefaultValue("ExternalOnly");
        builder.Entity<Dispute>().Property(entity => entity.UpdatedAt).IsConcurrencyToken();
        builder.Entity<Dispute>().Property(entity => entity.ExternalSettlementAmount).HasDefaultValue(0);
        builder.Entity<Dispute>()
            .HasIndex(entity => entity.BookingId)
            .IsUnique()
            .HasFilter("status <> 'Resolved' AND is_traffic_fine = FALSE");
        builder.Entity<DisputeEvidenceSubmission>().HasIndex(entity => new { entity.DisputeId, entity.SubmittedBy });
        builder.Entity<VehicleDocument>().HasIndex(entity => entity.VehicleId);
        builder.Entity<VehicleDocument>().HasIndex(entity => new { entity.VehicleId, entity.IsCurrent });
        builder.Entity<VehicleDocument>().HasIndex(entity => entity.VerificationStatus);
        builder.Entity<VehicleDocument>()
            .Property(entity => entity.VerificationStatus)
            .HasConversion<string>()
            .HasDefaultValue(VehicleDocumentVerificationStatus.Pending);
        builder.Entity<VehicleDocument>().Property(entity => entity.IsCurrent).HasDefaultValue(true);
        builder.Entity<VehicleDocument>().Property(entity => entity.OcrConfidence).HasPrecision(15, 2);
        builder.Entity<VehicleModelVariant>()
            .HasOne<DriverLicenseClass>()
            .WithMany()
            .HasForeignKey(entity => entity.RequiredLicenseClassId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CustomerProfile>().HasIndex(entity => entity.NationalIdHash);
        builder.Entity<CustomerDriverLicense>().HasIndex(entity => new { entity.UserId, entity.VehicleType }).IsUnique();
        builder.Entity<CustomerDriverLicense>().HasIndex(entity => entity.VerificationRequestId);
        builder.Entity<CustomerDriverLicense>().Property(entity => entity.OcrConfidence).HasPrecision(15, 2);
        builder.Entity<CustomerDriverLicense>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(entity => entity.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CustomerDriverLicense>()
            .HasOne<VerificationRequest>()
            .WithMany()
            .HasForeignKey(entity => entity.VerificationRequestId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<OwnerApplication>().HasIndex(entity => new { entity.UserId, entity.Status });
        builder.Entity<OwnerApplication>().HasIndex(entity => entity.NationalIdVerificationRequestId);
        builder.Entity<OwnerApplication>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(entity => entity.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<OwnerApplication>()
            .HasOne<VerificationRequest>()
            .WithMany()
            .HasForeignKey(entity => entity.NationalIdVerificationRequestId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<VerificationRequest>().Property(entity => entity.ExternalResultJson).HasColumnType("jsonb");
        builder.Entity<VerificationRequest>().Property(entity => entity.Confidence).HasPrecision(15, 2);
        builder.Entity<VerificationRequest>().HasIndex(entity => new { entity.UserId, entity.Type, entity.Status });
        builder.Entity<VerificationRequest>().HasIndex(entity => new { entity.UserId, entity.Type, entity.CreatedAt });
        builder.Entity<VerificationRequest>().HasIndex(entity => new { entity.UserId, entity.Type, entity.RequestedVehicleType });

        ReportCenterEntityConfiguration.Configure(builder);
        ViolationReportConfiguration.Configure(builder);
        SupportQualityEntityConfiguration.Configure(builder);
        VehicleAvailabilityAlertConfiguration.Configure(builder);
        ApplySnakeCaseColumnNames(builder);

        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
            {
                builder.Entity(entityType.ClrType).Property(nameof(BaseEntity.Id)).ValueGeneratedNever();
                builder.Entity(entityType.ClrType).HasQueryFilter(CreateSoftDeleteFilter(entityType.ClrType));
            }
        }
    }

    private static void ApplySnakeCaseColumnNames(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                property.SetColumnName(ToSnakeCase(property.Name));
            }
        }
    }

    private static string ToSnakeCase(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 8);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsUpper(character))
            {
                if (index > 0)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(character));
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => SaveChangesAsync(true, cancellationToken);

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        // All availability writers join the same SQL lock, including an enclosing assistant transaction.
        await using var guardTransaction = Database.IsRelational() && Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken) : null;
        if (Database.IsNpgsql()) await BookingWriteGuard.ApplyAsync(this, cancellationToken);
        var policyPages = await PreparePolicyRevisionsAsync(cancellationToken);
        var operationsAreas = _operationsChanges is null ? OperationsArea.None : OperationsChanges.Capture(ChangeTracker);
        int result;
        try { result = await SaveAuditedAsync(acceptAllChangesOnSuccess, cancellationToken); }
        catch (DbUpdateConcurrencyException) when (ChangeTracker.Entries<CmsPage>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new MoveVN.Application.Common.Exceptions.AppException(MoveVN.Application.Common.Errors.ErrorCode.CMS_PAGE_VERSION_CONFLICT);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23P01", ConstraintName: "bookings_committed_no_overlap" })
        {
            throw new MoveVN.Application.Common.Exceptions.AppException(MoveVN.Application.Common.Errors.ErrorCode.BOOKING_OVERLAP);
        }
        foreach (var page in policyPages)
            if (!await CmsPolicyRevisions.AnyAsync(r => r.PageId == page.Id && r.Version == page.Version, cancellationToken))
                CmsPolicyRevisions.Add(PolicyRevision(page));
        if (ChangeTracker.Entries<CmsPolicyRevision>().Any(e => e.State == EntityState.Added))
            await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (operationsAreas != OperationsArea.None)
            _operationsChanges!.Record(Database.CurrentTransaction?.GetDbTransaction(), operationsAreas);
        if (guardTransaction != null) await guardTransaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<List<CmsPage>> PreparePolicyRevisionsAsync(CancellationToken ct)
    {
        if (Model.FindEntityType(typeof(CmsPolicyRevision)) == null) return [];
        if (ChangeTracker.Entries<CmsPolicyRevision>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Published policy revisions are immutable.");
        var entries = ChangeTracker.Entries<CmsPage>().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        foreach (var entry in entries)
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                var previous = (CmsPage)entry.OriginalValues.ToObject();
                if (!await CmsPolicyRevisions.AnyAsync(r => r.PageId == previous.Id && r.Version == previous.Version, ct))
                    CmsPolicyRevisions.Add(PolicyRevision(previous));
                if (entry.State == EntityState.Modified && entry.Entity.Version <= previous.Version)
                    entry.Entity.Version = previous.Version + 1;
            }
            entry.Entity.ContentHash = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.ContentHash(entry.Entity.Content);
        }
        return entries.Where(e => e.State != EntityState.Deleted).Select(e => e.Entity).ToList();
    }

    private static CmsPolicyRevision PolicyRevision(CmsPage page) => new() { PageId = page.Id, Version = page.Version,
        ContentHash = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.ContentHash(page.Content),
        SnapshotJson = JsonSerializer.Serialize(new { page.Id, page.Version, page.Slug, page.Title, page.Content,
            page.PolicyKey, page.PolicyScope, page.EffectiveFromUtc, page.EffectiveToUtc, page.SupersedesPageId,
            page.IsActive, page.Status }) };

    private async Task<int> SaveAuditedAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken)
    {
        ApplyAuditInformation();
        if (_auditContext is null) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        var changes = AutomaticAuditCapture.Capture(ChangeTracker);
        changes.RemoveAll(change => _auditContext.IsCaptureSuppressed(change.EntityType, change.Id()));
        var explicitLogs = ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        if (changes.Count == 0 && explicitLogs.Count == 0) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        var actorIds = explicitLogs.Select(l => l.ActorId).Append(_auditContext.ActorId).Where(id => id is > 0).Select(id => id!.Value).Distinct().ToArray();
        var names = await Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
        foreach (var user in ChangeTracker.Entries<User>().Select(e => e.Entity).Where(u => actorIds.Contains(u.Id) && !string.IsNullOrWhiteSpace(u.FullName)))
            names.TryAdd(user.Id, user.FullName);
        var pending = !acceptAllChangesOnSuccess ? ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => (Entry: e, State: e.State, Original: e.OriginalValues.Clone())).ToList() : null;
        await using var transaction = Database.IsRelational() && Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            var changed = await base.SaveChangesAsync(true, cancellationToken);
            foreach (var change in changes)
            {
                var entityId = change.Id();
                Enqueue(new AuditLogDocument {
                    ActorId = _auditContext.ActorId, ActorName = names.GetValueOrDefault(_auditContext.ActorId ?? 0), ActorRole = _auditContext.ActorRole,
                    Action = change.Action, EntityType = change.EntityType, EntityId = entityId,
                    OldValue = change.Before is null ? null : JsonSerializer.Serialize(change.Before), NewValue = JsonSerializer.Serialize(change.After),
                });
            }
            foreach (var log in explicitLogs)
                Enqueue(new AuditLogDocument {
                    Id = ObjectId.GenerateNewId().ToString(), ActorId = log.ActorId, ActorName = names.GetValueOrDefault(log.ActorId ?? 0),
                    ActorRole = log.ActorRole ?? "System", Action = log.Action, EntityType = log.EntityType, EntityId = log.EntityId,
                    OldValue = log.OldValue, NewValue = log.NewValue, IpAddress = log.IpAddress, UserAgent = log.UserAgent, Timestamp = log.CreatedAt,
                    Source = "Business",
                }, log.Id);
            await base.SaveChangesAsync(true, cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            if (pending is not null)
                foreach (var item in pending)
                {
                    foreach (var key in item.Entry.Properties.Where(p => p.Metadata.IsPrimaryKey())) item.Original[key.Metadata.Name] = key.CurrentValue;
                    item.Entry.State = item.State;
                    item.Entry.OriginalValues.SetValues(item.Original);
                }
            return changed;
        }
        catch
        {
            if (transaction is not null) { await transaction.RollbackAsync(cancellationToken); ChangeTracker.Clear(); }
            throw;
        }
    }

    public void Enqueue(AuditLogDocument log, long? legacyAuditId = null)
    {
        log.Id ??= ObjectId.GenerateNewId().ToString();
        log.CorrelationId ??= _auditContext?.CorrelationId;
        log.IpAddress ??= _auditContext?.IpAddress;
        log.UserAgent ??= _auditContext?.UserAgent;
        log.Source ??= "Business";
        if (log.ActorId.HasValue && log.ActorId == _auditContext?.ActorId && log.ActorRole == "System") log.ActorRole = _auditContext.ActorRole;
        log.Outcome ??= "Succeeded";
        AuditOutboxEvents.Add(new AuditOutboxEvent { Payload = JsonSerializer.Serialize(log), LegacyAuditId = legacyAuditId });
    }

    private void ApplyAuditInformation()
    {
        ChangeTracker.DetectChanges();
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Modified))
        {
            var propertyName = entry.Entity switch
            {
                Wallet or WithdrawalRequest or TrafficFineCase => "Version",
                Booking or Payment or Contract => "Revision",
                _ => null
            };
            if (propertyName is not null)
            {
                var version = entry.Property(propertyName);
                version.CurrentValue = checked((int)version.OriginalValue! + 1);
            }
        }

        var entries = ChangeTracker.Entries<BaseEntity>();

        foreach (var entry in entries)
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = DateTime.UtcNow;
                entry.Entity.Id = entry.Entity.Id == Guid.Empty ? Guid.NewGuid() : entry.Entity.Id;
            }

            if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = DateTime.UtcNow;
            }

            if (entry.State == EntityState.Deleted)
            {
                entry.State = EntityState.Modified;
                entry.Entity.IsDeleted = true;
                entry.Entity.UpdatedAt = DateTime.UtcNow;
            }
        }
    }

    private static LambdaExpression CreateSoftDeleteFilter(Type entityType)
    {
        var parameter = Expression.Parameter(entityType, "e");
        var property = Expression.Property(parameter, nameof(BaseEntity.IsDeleted));
        var condition = Expression.Equal(property, Expression.Constant(false));
        return Expression.Lambda(condition, parameter);
    }
}

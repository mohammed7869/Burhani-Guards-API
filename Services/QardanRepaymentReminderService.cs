using BurhaniGuards.Api.Repositories;

namespace BurhaniGuards.Api.Services;

/// <summary>
/// Background service that checks sanctioned Qardan Hasana applications and sends
/// admin notifications 1 day before a repayment due date, on the due date itself,
/// and when an unpaid installment becomes overdue.
/// </summary>
public class QardanRepaymentReminderService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<QardanRepaymentReminderService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(30);

    public QardanRepaymentReminderService(
        IServiceScopeFactory scopeFactory,
        ILogger<QardanRepaymentReminderService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    private static DateTime GetIstNow()
    {
        TimeZoneInfo istZone;
        try
        {
            istZone = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            istZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        }
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, istZone);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait briefly so MySqlBootstrapper finishes initializing tables on startup
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAndSendRemindersAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error in QardanRepaymentReminderService cycle");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public async Task<int> CheckAndSendRemindersAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var qardanRepository = scope.ServiceProvider.GetRequiredService<IQardanHasanaRepository>();
        var repaymentRepository = scope.ServiceProvider.GetRequiredService<IQardanRepaymentRepository>();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var adminIds = await userRepository.GetAdminUserIdsAsync();
        if (adminIds.Count == 0)
        {
            _logger.LogDebug("No active admins found for Qardan repayment reminders.");
            return 0;
        }

        var sanctionedApps = await qardanRepository.GetAll("sanctioned");
        var todayIst = GetIstNow().Date;
        var sentCount = 0;

        foreach (var app in sanctionedApps)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (app.IsFullyPaid || app.RemainingAmount <= 0 || !app.NextInstallmentDate.HasValue)
                continue;

            var dueDate = app.NextInstallmentDate.Value.Date;
            var daysUntilDue = (dueDate - todayIst).Days;

            string? reminderType;
            string title;
            string urgencyText;
            DateTime sentDateKey;

            if (daysUntilDue == 1)
            {
                reminderType = "before_1d";
                title = $"Repayment Due Tomorrow — {app.ApplicationNo}";
                urgencyText = "due tomorrow";
                sentDateKey = todayIst;
            }
            else if (daysUntilDue == 0)
            {
                reminderType = "due_today";
                title = $"Repayment Due Today — {app.ApplicationNo}";
                urgencyText = "due today";
                sentDateKey = todayIst;
            }
            else
            {
                continue;
            }

            var instKey = app.NextInstallmentNumber ?? 0;
            var claimed = await repaymentRepository.TryClaimReminderAsync(
                app.Id, instKey, dueDate, reminderType, sentDateKey);

            if (!claimed)
                continue;

            var memberLabel = !string.IsNullOrWhiteSpace(app.ApplicantMemberName)
                ? app.ApplicantMemberName
                : app.ApplicantName;
            var dueAmount = app.NextInstallmentAmount ?? app.InstallmentAmount ?? app.RemainingAmount;
            var instLabel = app.NextInstallmentNumber.HasValue && app.NumberOfMonths.HasValue
                ? $"Installment #{app.NextInstallmentNumber}/{app.NumberOfMonths}"
                : "Pending installment";

            var body = $"{memberLabel} (ITS: {app.ApplicantItsId}, Mob: {app.ApplicantMobile}, {app.ApplicantJamaat}) — " +
                       $"{instLabel} of ₹{dueAmount:N0} is {urgencyText} ({dueDate:dd MMM yyyy}). " +
                       $"Pending balance: ₹{app.RemainingAmount:N0}.";

            try
            {
                await notificationService.SendToUsersAsync(
                    adminIds,
                    title,
                    body,
                    "qardan",
                    app.Id.ToString());

                sentCount++;
                _logger.LogInformation(
                    "Sent {ReminderType} repayment reminder for {AppNo} (Installment #{Inst}) to {AdminCount} admin(s).",
                    reminderType, app.ApplicationNo, instKey, adminIds.Count);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to send {ReminderType} reminder for {AppNo}; releasing claim for retry.",
                    reminderType, app.ApplicationNo);

                await repaymentRepository.ReleaseReminderClaimAsync(
                    app.Id, instKey, reminderType, sentDateKey);
            }
        }

        return sentCount;
    }
}


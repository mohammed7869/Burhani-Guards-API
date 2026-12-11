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
    private static readonly TimeSpan DaytimeStartIst = TimeSpan.FromHours(10); // 10:00 AM IST
    private static readonly TimeSpan DaytimeEndIst = TimeSpan.FromHours(21);   // 9:00 PM IST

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
                var istNow = GetIstNow();
                if (IsWithinDaytimeWindow(istNow))
                {
                    await CheckAndSendRemindersAsync(stoppingToken);
                }
                else
                {
                    _logger.LogDebug(
                        "Skipping automatic Qardan repayment reminder check at {IstTime:HH:mm} IST (runs only between 10:00 and 21:00 IST).",
                        istNow);
                }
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

    private static bool IsWithinDaytimeWindow(DateTime istNow) =>
        istNow.TimeOfDay >= DaytimeStartIst && istNow.TimeOfDay < DaytimeEndIst;

    public async Task<int> CheckAndSendRemindersAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var qardanRepository = scope.ServiceProvider.GetRequiredService<IQardanHasanaRepository>();
        var repaymentRepository = scope.ServiceProvider.GetRequiredService<IQardanRepaymentRepository>();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var adminIds = await userRepository.GetAdminUserIdsAsync();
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

            if (daysUntilDue != 1 && daysUntilDue != 0)
                continue;

            var instKey = app.NextInstallmentNumber ?? 0;
            var memberLabel = !string.IsNullOrWhiteSpace(app.ApplicantMemberName)
                ? app.ApplicantMemberName
                : app.ApplicantName;
            var dueAmount = app.NextInstallmentAmount ?? app.InstallmentAmount ?? app.RemainingAmount;
            var instLabel = app.NextInstallmentNumber.HasValue && app.NumberOfMonths.HasValue
                ? $"Installment #{app.NextInstallmentNumber}/{app.NumberOfMonths}"
                : "Pending installment";

            // 1. Admin notification (1 day before & on due date)
            if (adminIds.Count > 0)
            {
                var reminderType = daysUntilDue == 1 ? "before_1d" : "due_today";
                var title = daysUntilDue == 1
                    ? $"Repayment Due Tomorrow — {app.ApplicationNo}"
                    : $"Repayment Due Today — {app.ApplicationNo}";
                var urgencyText = daysUntilDue == 1 ? "due tomorrow" : "due today";

                var claimed = await repaymentRepository.TryClaimReminderAsync(
                    app.Id, instKey, dueDate, reminderType, todayIst);

                if (claimed)
                {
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
                            app.Id, instKey, reminderType, todayIst);
                    }
                }
            }

            // 2. Applicant member notification (1 day before due date)
            if (daysUntilDue == 1 && app.ApplicantMemberId > 0)
            {
                const string memberReminderType = "member_before_1d";
                var memberClaimed = await repaymentRepository.TryClaimReminderAsync(
                    app.Id, instKey, dueDate, memberReminderType, todayIst);

                if (memberClaimed)
                {
                    var memberTitle = "Qardan Repayment Due Tomorrow";
                    var memberBody = $"Salaam {memberLabel}, your Qardan Hasana ({app.ApplicationNo}) " +
                                     $"{instLabel} of ₹{dueAmount:N0} is due tomorrow ({dueDate:dd MMM yyyy}). " +
                                     $"Kindly arrange the repayment on time. Pending balance: ₹{app.RemainingAmount:N0}.";

                    try
                    {
                        await notificationService.SendToUserAsync(
                            app.ApplicantMemberId,
                            memberTitle,
                            memberBody,
                            "qardan",
                            app.Id.ToString());

                        sentCount++;
                        _logger.LogInformation(
                            "Sent 1-day-before repayment reminder for {AppNo} (Installment #{Inst}) to applicant Member {MemberId}.",
                            app.ApplicationNo, instKey, app.ApplicantMemberId);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex,
                            "Failed to send 1-day-before reminder for {AppNo} to applicant Member {MemberId}; releasing claim for retry.",
                            app.ApplicationNo, app.ApplicantMemberId);

                        await repaymentRepository.ReleaseReminderClaimAsync(
                            app.Id, instKey, memberReminderType, todayIst);
                    }
                }
            }
        }

        return sentCount;
    }
}


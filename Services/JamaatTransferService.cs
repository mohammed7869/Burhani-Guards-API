using BurhaniGuards.Api.BusinessModel;
using BurhaniGuards.Api.Constants;
using BurhaniGuards.Api.Contracts.Requests;
using BurhaniGuards.Api.Domain;
using BurhaniGuards.Api.Repositories;
using BurhaniGuards.Api.Repositories.Interfaces;

namespace BurhaniGuards.Api.Services;

public class JamaatTransferService : IJamaatTransferService
{
    private const string TransferNotificationType = "transfer";

    private readonly IJamaatTransferRepository _transferRepo;
    private readonly IUserRepository _userRepo;
    private readonly IActivityLogService _activityLogService;
    private readonly INotificationService _notificationService;
    private readonly ILogger<JamaatTransferService> _logger;

    public JamaatTransferService(
        IJamaatTransferRepository transferRepo,
        IUserRepository userRepo,
        IActivityLogService activityLogService,
        INotificationService notificationService,
        ILogger<JamaatTransferService> logger)
    {
        _transferRepo = transferRepo;
        _userRepo = userRepo;
        _activityLogService = activityLogService;
        _notificationService = notificationService;
        _logger = logger;
    }

    public async Task<int> InitiateTransferAsync(InitiateJamaatTransferRequest request, int currentUserId)
    {
        var member = await _userRepo.SelectUser(request.MemberId);
        if (member == null)
            throw new Exception("Member not found");

        var toJamaatText = Jamaat.GetJamaatText(request.ToJamaatId);
        if (toJamaatText == "Unknown")
            throw new Exception("Invalid target Jamaat");

        var toJamiyatId = member.JamiyatId ?? Jamiyat.GetJamiyatId(member.Jamiyat);
        var toJamiyatText = member.Jamiyat ?? Jamiyat.GetJamiyatText(toJamiyatId);

        // Validate Jamiyat match
        if (toJamiyatId == null || string.IsNullOrWhiteSpace(toJamiyatText) || toJamiyatText == "Unknown")
            throw new Exception("Member Jamiyat information is missing");

        var fromJamaatId = member.JamaatId ?? Jamaat.GetJamaatId(member.Jamaat) ?? 0;
        var fromJamaatText = !string.IsNullOrWhiteSpace(member.Jamaat)
            ? member.Jamaat
            : Jamaat.GetJamaatText(fromJamaatId);

        // Check if pending transfer already exists
        var existingTransfers = await _transferRepo.GetByMemberIdAsync(request.MemberId);
        if (existingTransfers.Any(t => t.Status == "PENDING" || t.Status == "ACCEPTED"))
            throw new Exception("Member already has a pending or accepted transfer request.");

        var transfer = new JamaatTransfer
        {
            MemberId = (int)member.Id,
            MemberItsId = member.ItsId ?? "",
            FromJamaatId = fromJamaatId,
            FromJamaat = fromJamaatText,
            ToJamaatId = request.ToJamaatId,
            ToJamaat = toJamaatText,
            JamiyatId = toJamiyatId.Value,
            Jamiyat = toJamiyatText,
            Status = "PENDING",
            InitiatedById = currentUserId,
            InitiatedAt = DateTime.UtcNow
        };

        var transferId = await _transferRepo.CreateAsync(transfer);

        var currentUser = await _userRepo.SelectUser(currentUserId);

        await _activityLogService.LogAsync(new ActivityLogModel
        {
            EntityType = "JamaatTransfer",
            EntityId = transferId,
            Action = "TRANSFER_INITIATED",
            PerformedBy = currentUser?.FullName,
            PerformedById = currentUserId,
            PerformedByRole = currentUser?.Rank,
            TargetMemberId = (int)member.Id,
            TargetMemberName = member.FullName,
            OldValue = fromJamaatText,
            NewValue = toJamaatText,
            Details = $"Transfer initiated to {toJamaatText}"
        });

        var refId = transferId.ToString();
        var memberId = (int)member.Id;

        // 1. Notify the member being transferred
        await TryNotifyAsync(
            () => _notificationService.SendToUserAsync(
                memberId,
                "Jamaat Transfer Initiated",
                $"A transfer request has been initiated to move you from {fromJamaatText} to {toJamaatText}.",
                TransferNotificationType,
                refId),
            $"initiate-member:{transferId}");

        // 2. Notify Receiving Mohalla Captain(s)
        await TryNotifyAsync(async () =>
        {
            var receiverCaptains = (await _userRepo.GetCaptainUserIdsByJamaatAsync(request.ToJamaatId, toJamaatText))
                .Where(id => id != memberId)
                .Distinct()
                .ToList();

            if (receiverCaptains.Count > 0)
            {
                await _notificationService.SendToUsersAsync(
                    receiverCaptains,
                    "Incoming Transfer Request",
                    $"{member.FullName} (ITS: {member.ItsId}) transfer request from {fromJamaatText} to {toJamaatText} awaits your acceptance.",
                    TransferNotificationType,
                    refId);
            }
        }, $"initiate-receiver-captain:{transferId}");

        // 3. Notify Admin(s)
        await TryNotifyAsync(async () =>
        {
            var adminIds = (await _userRepo.GetAdminUserIdsAsync())
                .Distinct()
                .ToList();

            if (adminIds.Count > 0)
            {
                await _notificationService.SendToUsersAsync(
                    adminIds,
                    "New Transfer Request Initiated",
                    $"{member.FullName} (ITS: {member.ItsId}) transfer from {fromJamaatText} to {toJamaatText} has been initiated.",
                    TransferNotificationType,
                    refId);
            }
        }, $"initiate-admin:{transferId}");

        // 4. Notify Exit Team Captain(s) if initiated by someone else (e.g., member or admin)
        await TryNotifyAsync(async () =>
        {
            var exitCaptains = (await _userRepo.GetCaptainUserIdsByJamaatAsync(fromJamaatId, fromJamaatText))
                .Where(id => id != currentUserId && id != memberId)
                .Distinct()
                .ToList();

            if (exitCaptains.Count > 0)
            {
                await _notificationService.SendToUsersAsync(
                    exitCaptains,
                    "Outgoing Transfer Request",
                    $"A transfer request has been initiated for {member.FullName} (ITS: {member.ItsId}) from {fromJamaatText} to {toJamaatText}.",
                    TransferNotificationType,
                    refId);
            }
        }, $"initiate-exit-captain:{transferId}");

        return transferId;
    }

    public async Task<bool> AcceptTransferAsync(int id, int currentUserId)
    {
        var transfer = await _transferRepo.GetByIdAsync(id);
        if (transfer == null) throw new Exception("Transfer not found");
        if (transfer.Status != "PENDING") throw new Exception("Transfer is not in PENDING state");

        var success = await _transferRepo.UpdateStatusAsync(id, "ACCEPTED", currentUserId, DateTime.UtcNow);
        if (success)
        {
            var currentUser = await _userRepo.SelectUser(currentUserId);
            var member = await _userRepo.SelectUser(transfer.MemberId);
            var memberName = member?.FullName ?? transfer.MemberName;

            await _activityLogService.LogAsync(new ActivityLogModel
            {
                EntityType = "JamaatTransfer",
                EntityId = id,
                Action = "TRANSFER_ACCEPTED",
                PerformedBy = currentUser?.FullName,
                PerformedById = currentUserId,
                PerformedByRole = currentUser?.Rank,
                TargetMemberId = transfer.MemberId,
                TargetMemberName = memberName,
                OldValue = "PENDING",
                NewValue = "ACCEPTED",
                Details = "Transfer accepted by target jamaat captain"
            });

            var refId = id.ToString();

            // Notify Admins that transfer awaits their approval
            await TryNotifyAsync(async () =>
            {
                var adminIds = (await _userRepo.GetAdminUserIdsAsync())
                    .Distinct()
                    .ToList();

                if (adminIds.Count > 0)
                {
                    await _notificationService.SendToUsersAsync(
                        adminIds,
                        "Transfer Request Accepted",
                        $"Transfer for {memberName} (ITS: {transfer.MemberItsId}) from {transfer.FromJamaat} to {transfer.ToJamaat} was accepted and awaits your approval.",
                        TransferNotificationType,
                        refId);
                }
            }, $"accept-admin:{id}");
        }
        return success;
    }

    public async Task<bool> ApproveTransferAsync(int id, int currentUserId)
    {
        var transfer = await _transferRepo.GetByIdAsync(id);
        if (transfer == null) throw new Exception("Transfer not found");
        if (transfer.Status != "ACCEPTED") throw new Exception("Transfer must be ACCEPTED by target captain first");

        var success = await _transferRepo.UpdateStatusAsync(id, "APPROVED", currentUserId, DateTime.UtcNow);
        if (success)
        {
            // Update actual member record
            await _userRepo.UpdateJamaatAsync(
                transfer.MemberId,
                transfer.ToJamaatId,
                transfer.ToJamaat,
                transfer.JamiyatId,
                transfer.Jamiyat
            );

            var currentUser = await _userRepo.SelectUser(currentUserId);
            var member = await _userRepo.SelectUser(transfer.MemberId);
            var memberName = member?.FullName ?? transfer.MemberName;

            await _activityLogService.LogAsync(new ActivityLogModel
            {
                EntityType = "JamaatTransfer",
                EntityId = id,
                Action = "TRANSFER_APPROVED",
                PerformedBy = currentUser?.FullName,
                PerformedById = currentUserId,
                PerformedByRole = currentUser?.Rank,
                TargetMemberId = transfer.MemberId,
                TargetMemberName = memberName,
                OldValue = transfer.FromJamaat,
                NewValue = transfer.ToJamaat,
                Details = "Transfer officially approved by Admin"
            });

            var refId = id.ToString();

            // 1. Notify Member who is transferred
            await TryNotifyAsync(
                () => _notificationService.SendToUserAsync(
                    transfer.MemberId,
                    "Jamaat Transfer Approved",
                    $"Your transfer from {transfer.FromJamaat} to {transfer.ToJamaat} has been approved by Admin.",
                    TransferNotificationType,
                    refId),
                $"approve-member:{id}");

            // 2. Notify Receiving team captain(s)
            await TryNotifyAsync(async () =>
            {
                var receiverCaptains = (await _userRepo.GetCaptainUserIdsByJamaatAsync(transfer.ToJamaatId, transfer.ToJamaat))
                    .Where(uid => uid != transfer.MemberId)
                    .Distinct()
                    .ToList();

                if (receiverCaptains.Count > 0)
                {
                    await _notificationService.SendToUsersAsync(
                        receiverCaptains,
                        "Member Transfer Approved",
                        $"{memberName} (ITS: {transfer.MemberItsId}) has been officially transferred from {transfer.FromJamaat} to your Jamaat ({transfer.ToJamaat}).",
                        TransferNotificationType,
                        refId);
                }
            }, $"approve-receiver-captain:{id}");

            // 3. Notify Exit team captain(s)
            await TryNotifyAsync(async () =>
            {
                var exitCaptains = (await _userRepo.GetCaptainUserIdsByJamaatAsync(transfer.FromJamaatId, transfer.FromJamaat))
                    .Where(uid => uid != transfer.MemberId)
                    .Distinct()
                    .ToList();

                if (exitCaptains.Count > 0)
                {
                    await _notificationService.SendToUsersAsync(
                        exitCaptains,
                        "Member Transfer Approved",
                        $"{memberName} (ITS: {transfer.MemberItsId}) has been officially transferred from your Jamaat ({transfer.FromJamaat}) to {transfer.ToJamaat}.",
                        TransferNotificationType,
                        refId);
                }
            }, $"approve-exit-captain:{id}");
        }
        return success;
    }

    public async Task<bool> RejectTransferAsync(int id, RejectJamaatTransferRequest request, int currentUserId)
    {
        var transfer = await _transferRepo.GetByIdAsync(id);
        if (transfer == null) throw new Exception("Transfer not found");
        if (transfer.Status == "APPROVED" || transfer.Status == "REJECTED")
            throw new Exception("Transfer is already completed");

        var success = await _transferRepo.UpdateStatusAsync(id, "REJECTED", currentUserId, DateTime.UtcNow, request.Reason);
        if (success)
        {
            var currentUser = await _userRepo.SelectUser(currentUserId);
            var member = await _userRepo.SelectUser(transfer.MemberId);
            var memberName = member?.FullName ?? transfer.MemberName;

            await _activityLogService.LogAsync(new ActivityLogModel
            {
                EntityType = "JamaatTransfer",
                EntityId = id,
                Action = "TRANSFER_REJECTED",
                PerformedBy = currentUser?.FullName,
                PerformedById = currentUserId,
                PerformedByRole = currentUser?.Rank,
                TargetMemberId = transfer.MemberId,
                TargetMemberName = memberName,
                OldValue = transfer.Status,
                NewValue = "REJECTED",
                Details = $"Reason: {request.Reason}"
            });

            var refId = id.ToString();

            // Notify Member if not the rejector
            if (transfer.MemberId != currentUserId)
            {
                await TryNotifyAsync(
                    () => _notificationService.SendToUserAsync(
                        transfer.MemberId,
                        "Jamaat Transfer Rejected",
                        $"Your transfer from {transfer.FromJamaat} to {transfer.ToJamaat} was rejected. Reason: {request.Reason}",
                        TransferNotificationType,
                        refId),
                    $"reject-member:{id}");
            }

            // Notify Exit & Receiving team captains (excluding the person who rejected and the member)
            await TryNotifyAsync(async () =>
            {
                var exitCaptains = await _userRepo.GetCaptainUserIdsByJamaatAsync(transfer.FromJamaatId, transfer.FromJamaat);
                var receiverCaptains = await _userRepo.GetCaptainUserIdsByJamaatAsync(transfer.ToJamaatId, transfer.ToJamaat);

                var captainIds = exitCaptains
                    .Concat(receiverCaptains)
                    .Where(uid => uid != currentUserId && uid != transfer.MemberId)
                    .Distinct()
                    .ToList();

                if (captainIds.Count > 0)
                {
                    await _notificationService.SendToUsersAsync(
                        captainIds,
                        "Jamaat Transfer Rejected",
                        $"Transfer request for {memberName} (ITS: {transfer.MemberItsId}) from {transfer.FromJamaat} to {transfer.ToJamaat} was rejected. Reason: {request.Reason}",
                        TransferNotificationType,
                        refId);
                }
            }, $"reject-captains:{id}");
        }
        return success;
    }

    private async Task TryNotifyAsync(Func<Task> sendAction, string context)
    {
        try
        {
            await sendAction();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send JamaatTransfer notification ({Context})", context);
        }
    }

    public async Task<IEnumerable<JamaatTransfer>> GetByMemberIdAsync(int memberId) => 
        await _transferRepo.GetByMemberIdAsync(memberId);

    public async Task<IEnumerable<JamaatTransfer>> GetPendingByFromJamaatIdAsync(int fromJamaatId) => 
        await _transferRepo.GetPendingByFromJamaatIdAsync(fromJamaatId);

    public async Task<IEnumerable<JamaatTransfer>> GetPendingByToJamaatIdAsync(int toJamaatId) => 
        await _transferRepo.GetPendingByToJamaatIdAsync(toJamaatId);

    public async Task<IEnumerable<JamaatTransfer>> GetAllByStatusAsync(string status) => 
        await _transferRepo.GetAllByStatusAsync(status);

    public async Task<JamaatTransfer?> GetByIdAsync(int id) => 
        await _transferRepo.GetByIdAsync(id);

    public async Task<IEnumerable<JamaatTransfer>> GetHistoryByJamaatIdAsync(int jamaatId) => 
        await _transferRepo.GetHistoryByJamaatIdAsync(jamaatId);

    public async Task<IEnumerable<JamaatTransfer>> GetHistoryAsync() => 
        await _transferRepo.GetHistoryAsync();
}

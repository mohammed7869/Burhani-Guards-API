using System.Text.Json;
using BurhaniGuards.Api.BusinessModel;
using BurhaniGuards.Api.Constants;
using BurhaniGuards.Api.Contracts.Requests;
using BurhaniGuards.Api.Contracts.Responses;
using BurhaniGuards.Api.Repositories;
using BurhaniGuards.Api.ViewModel;

namespace BurhaniGuards.Api.Services;

public class MedicalAssistanceService : IMedicalAssistanceService
{
    private readonly IMedicalAssistanceRepository _repository;
    private readonly IUserRepository _userRepository;
    private readonly IActivityLogService _activityLogService;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public MedicalAssistanceService(
        IMedicalAssistanceRepository repository,
        IUserRepository userRepository,
        IActivityLogService activityLogService,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _userRepository = userRepository;
        _activityLogService = activityLogService;
        _httpContextAccessor = httpContextAccessor;
    }

    private string? GetClientIpAddress() =>
        _httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString();

    private static DateTime GetIstDate()
    {
        TimeZoneInfo istZone;
        try
        {
            istZone = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                istZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
            }
            catch (TimeZoneNotFoundException)
            {
                istZone = TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
            }
        }
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, istZone).Date;
    }

    public async Task<MedicalAssistanceResponse> Create(CreateMedicalAssistanceRequest request, CurrentUserViewModel currentUser)
    {
        // Resource Admin (role 7) can submit on behalf of any member; others submit for themselves
        var isAdmin = currentUser.roles == MemberRank.ResourceAdmin;
        var targetMemberId = (isAdmin && request.ApplicantMemberId.HasValue && request.ApplicantMemberId.Value > 0)
            ? request.ApplicantMemberId.Value
            : currentUser.id;

        var applicantMember = await _userRepository.SelectUser(targetMemberId);
        if (applicantMember == null)
        {
            throw new Exception("Applicant member not found.");
        }

        if (!request.TermsAccepted)
        {
            throw new Exception("You must accept the declaration before submitting.");
        }

        if (string.IsNullOrWhiteSpace(request.PatientName))
            throw new Exception("Patient name is required.");
        if (request.PatientAge <= 0 || request.PatientAge > 130)
            throw new Exception("Please enter a valid patient age.");

        var cleanedAadhaar = new string((request.AadhaarNo ?? string.Empty).Where(char.IsDigit).ToArray());
        if (cleanedAadhaar.Length != 12)
            throw new Exception("Please enter a valid 12-digit Aadhaar number.");

        if (string.IsNullOrWhiteSpace(request.Address))
            throw new Exception("Address is required.");

        var occupation = request.Occupation?.Trim() ?? string.Empty;
        if (!string.Equals(occupation, "Business", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(occupation, "Service", StringComparison.OrdinalIgnoreCase))
        {
            throw new Exception("Occupation must be Business or Service.");
        }
        occupation = char.ToUpper(occupation[0]) + occupation[1..].ToLower();

        var houseType = request.HouseType?.Trim() ?? string.Empty;
        if (!string.Equals(houseType, "Owned", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(houseType, "Rented", StringComparison.OrdinalIgnoreCase))
        {
            throw new Exception("House type must be Owned or Rented.");
        }
        houseType = char.ToUpper(houseType[0]) + houseType[1..].ToLower();

        if (request.FamilyMembers <= 0)
            throw new Exception("Family members must be at least 1.");
        if (request.EarningMembers < 0 || request.EarningMembers > request.FamilyMembers)
            throw new Exception("Earning members cannot exceed total family members.");
        if (request.FamilyIncome < 0 || request.TotalExpenses < 0 || request.SelfContribution < 0)
            throw new Exception("Financial amounts cannot be negative.");
        if (string.IsNullOrWhiteSpace(request.MedicalCondition))
            throw new Exception("Brief details / medical condition is required.");
        if (request.EstimatedExpenses <= 0)
            throw new Exception("Estimated medical expenses must be greater than 0.");

        var applicationNo = await _repository.GenerateApplicationNo();
        var submittedByRole = isAdmin
            ? "Admin"
            : (currentUser.roles == MemberRank.Captain || currentUser.roles == MemberRank.MajorCaptain)
                ? "Captain"
                : "Member";

        var id = await _repository.Create(
            applicationNo: applicationNo,
            applicantMemberId: (int)applicantMember.Id,
            applicantItsId: applicantMember.ItsId ?? string.Empty,
            applicantName: applicantMember.FullName,
            applicantJamaat: applicantMember.Jamaat ?? string.Empty,
            applicantJamaatId: applicantMember.JamaatId,
            applicantMobile: applicantMember.Contact,
            applicantPhotoUrl: applicantMember.Profile,
            applicationDate: GetIstDate(),
            patientName: request.PatientName.Trim(),
            patientAge: request.PatientAge,
            aadhaarNo: cleanedAadhaar,
            address: request.Address.Trim(),
            occupation: occupation,
            houseType: houseType,
            shopName: string.IsNullOrWhiteSpace(request.ShopName) ? null : request.ShopName.Trim(),
            monthlyRent: houseType == "Rented" ? request.MonthlyRent : null,
            familyMembers: request.FamilyMembers,
            earningMembers: request.EarningMembers,
            familyIncome: request.FamilyIncome,
            totalExpenses: request.TotalExpenses,
            selfContribution: request.SelfContribution,
            appliedOtherSociety: request.AppliedOtherSociety,
            opinionBy: string.IsNullOrWhiteSpace(request.OpinionBy) ? null : request.OpinionBy.Trim(),
            medicalCondition: request.MedicalCondition.Trim(),
            estimatedExpenses: request.EstimatedExpenses,
            remarks: string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim(),
            termsAccepted: request.TermsAccepted,
            submittedByMemberId: currentUser.id,
            submittedByRole: submittedByRole
        );

        await _activityLogService.LogAsync(new ActivityLogModel
        {
            EntityType = ActivityEntityType.MedicalAssistance,
            EntityId = id,
            Action = ActivityAction.MedicalAssistanceSubmitted,
            PerformedBy = currentUser.fullName,
            PerformedById = currentUser.id,
            PerformedByRole = submittedByRole,
            TargetMemberId = (int)applicantMember.Id,
            TargetMemberName = $"{applicantMember.FullName} (ITS: {applicantMember.ItsId})",
            OldValue = null,
            NewValue = "pending",
            Details = JsonSerializer.Serialize(new
            {
                applicationNo,
                applicantName = applicantMember.FullName,
                patientName = request.PatientName.Trim(),
                estimatedExpenses = request.EstimatedExpenses,
                jamaat = applicantMember.Jamaat,
                submittedByRole
            }),
            IpAddress = GetClientIpAddress(),
            CreatedAt = DateTime.UtcNow
        });

        var created = await _repository.GetById(id);
        return created ?? throw new Exception("Failed to retrieve created Medical Assistance application.");
    }

    public async Task<MedicalAssistanceResponse?> GetById(int id) => await _repository.GetById(id);

    public async Task<IEnumerable<MedicalAssistanceListResponse>> GetAll(string? status = null) =>
        await _repository.GetAll(status);

    public async Task<IEnumerable<MedicalAssistanceListResponse>> GetMyApplications(int memberId) =>
        await _repository.GetByMemberId(memberId);

    public async Task<MedicalAssistanceResponse> Review(int id, ReviewMedicalAssistanceRequest request, CurrentUserViewModel adminUser)
    {
        var existing = await _repository.GetById(id);
        if (existing == null)
        {
            throw new Exception("Medical Assistance application not found.");
        }

        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            normalizedStatus = request.Status.Trim().ToLowerInvariant();
            if (normalizedStatus != "pending" && normalizedStatus != "approved" && normalizedStatus != "rejected")
            {
                throw new Exception("Status must be 'pending', 'approved', or 'rejected'.");
            }
        }

        if (normalizedStatus == "approved" && request.ApprovedAmount.HasValue && request.ApprovedAmount.Value < 0)
        {
            throw new Exception("Approved amount cannot be negative.");
        }

        await _repository.ReviewAndUpdateStatus(
            id: id,
            opinionBy: string.IsNullOrWhiteSpace(request.OpinionBy) ? null : request.OpinionBy.Trim(),
            medicalCondition: string.IsNullOrWhiteSpace(request.MedicalCondition) ? null : request.MedicalCondition.Trim(),
            estimatedExpenses: request.EstimatedExpenses,
            remarks: string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim(),
            status: normalizedStatus,
            approvedAmount: request.ApprovedAmount,
            rejectionReason: string.IsNullOrWhiteSpace(request.RejectionReason) ? null : request.RejectionReason.Trim(),
            reviewedBy: adminUser.id
        );

        var updated = await _repository.GetById(id)
               ?? throw new Exception("Failed to retrieve updated Medical Assistance application.");

        var action = normalizedStatus == "approved" && !string.Equals(existing.Status, "approved", StringComparison.OrdinalIgnoreCase)
            ? ActivityAction.MedicalAssistanceApproved
            : normalizedStatus == "rejected" && !string.Equals(existing.Status, "rejected", StringComparison.OrdinalIgnoreCase)
                ? ActivityAction.MedicalAssistanceRejected
                : ActivityAction.MedicalAssistanceReviewUpdated;

        await _activityLogService.LogAsync(new ActivityLogModel
        {
            EntityType = ActivityEntityType.MedicalAssistance,
            EntityId = id,
            Action = action,
            PerformedBy = adminUser.fullName,
            PerformedById = adminUser.id,
            PerformedByRole = "Resource Admin",
            TargetMemberId = existing.ApplicantMemberId,
            TargetMemberName = $"{existing.ApplicantName} (ITS: {existing.ApplicantItsId})",
            OldValue = existing.Status,
            NewValue = updated.Status,
            Details = JsonSerializer.Serialize(new
            {
                applicationNo = existing.ApplicationNo,
                applicantName = existing.ApplicantName,
                patientName = existing.PatientName,
                estimatedExpenses = updated.EstimatedExpenses,
                approvedAmount = updated.ApprovedAmount,
                opinionBy = updated.OpinionBy,
                remarks = updated.Remarks,
                reason = updated.RejectionReason
            }),
            IpAddress = GetClientIpAddress(),
            CreatedAt = DateTime.UtcNow
        });

        return updated;
    }
}

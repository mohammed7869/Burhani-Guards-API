namespace BurhaniGuards.Api.Contracts.Requests;

public sealed record CreateMedicalAssistanceRequest(
    int? ApplicantMemberId, // Optional: Resource Admin (role 7) can submit on behalf of any member
    string PatientName,
    int PatientAge,
    string AadhaarNo,
    string Address,
    string Occupation, // "Business" or "Service"
    string HouseType,  // "Owned" or "Rented"
    string? ShopName,
    decimal? MonthlyRent,
    int FamilyMembers,
    int EarningMembers,
    decimal FamilyIncome,
    decimal TotalExpenses,
    decimal SelfContribution,
    bool AppliedOtherSociety,
    string? OpinionBy,
    string MedicalCondition,
    decimal EstimatedExpenses,
    string? Remarks,
    bool TermsAccepted
);

public sealed record ReviewMedicalAssistanceRequest(
    string? OpinionBy,
    string? MedicalCondition,
    decimal? EstimatedExpenses,
    string? Remarks,
    string? Status, // "pending", "approved", "rejected"
    decimal? ApprovedAmount,
    string? RejectionReason
);

namespace BurhaniGuards.Api.Domain;

/// <summary>
/// Medical Assistance application entity from MySQL medical_assistance table
/// </summary>
public sealed class MedicalAssistance
{
    public int Id { get; init; }
    public string ApplicationNo { get; init; } = string.Empty;

    // Applicant Information (from members table)
    public int ApplicantMemberId { get; init; }
    public string ApplicantItsId { get; init; } = string.Empty;
    public string ApplicantName { get; init; } = string.Empty;
    public string ApplicantJamaat { get; init; } = string.Empty;
    public int? ApplicantJamaatId { get; init; }
    public string? ApplicantMobile { get; init; }
    public string? ApplicantPhotoUrl { get; init; }
    public DateTime ApplicationDate { get; init; }

    // Section 1: Application Details
    public string PatientName { get; init; } = string.Empty;
    public int PatientAge { get; init; }
    public string AadhaarNo { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public string Occupation { get; init; } = string.Empty; // "Business" or "Service"
    public string HouseType { get; init; } = string.Empty;  // "Owned" or "Rented"
    public string? ShopName { get; init; }
    public decimal? MonthlyRent { get; init; }
    public int FamilyMembers { get; init; }
    public int EarningMembers { get; init; }
    public decimal FamilyIncome { get; init; }
    public decimal TotalExpenses { get; init; }
    public decimal SelfContribution { get; init; }
    public bool AppliedOtherSociety { get; init; }

    // Section 2: Medical Review & Recommendation
    public string? OpinionBy { get; init; }
    public string MedicalCondition { get; init; } = string.Empty;
    public decimal EstimatedExpenses { get; init; }
    public string? Remarks { get; init; }

    // Section 3: Digital Declaration & Workflow
    public bool TermsAccepted { get; init; }
    public string Status { get; init; } = "pending";
    public decimal? ApprovedAmount { get; init; }
    public string? RejectionReason { get; init; }
    public int SubmittedByMemberId { get; init; }
    public string SubmittedByRole { get; init; } = "Member";
    public int? ReviewedBy { get; init; }
    public DateTime? ReviewedAt { get; init; }

    // Timestamps
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

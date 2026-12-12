using BurhaniGuards.Api.Contracts.Responses;

namespace BurhaniGuards.Api.Repositories;

public interface IMedicalAssistanceRepository
{
    Task<int> Create(
        string applicationNo,
        int applicantMemberId,
        string applicantItsId,
        string applicantName,
        string applicantJamaat,
        int? applicantJamaatId,
        string? applicantMobile,
        string? applicantPhotoUrl,
        DateTime applicationDate,
        string patientName,
        int patientAge,
        string aadhaarNo,
        string address,
        string occupation,
        string houseType,
        string? shopName,
        decimal? monthlyRent,
        int familyMembers,
        int earningMembers,
        decimal familyIncome,
        decimal totalExpenses,
        decimal selfContribution,
        bool appliedOtherSociety,
        string? opinionBy,
        string medicalCondition,
        decimal estimatedExpenses,
        string? remarks,
        bool termsAccepted,
        int submittedByMemberId,
        string submittedByRole);

    Task<MedicalAssistanceResponse?> GetById(int id);
    Task<IEnumerable<MedicalAssistanceListResponse>> GetAll(string? status = null);
    Task<IEnumerable<MedicalAssistanceListResponse>> GetByMemberId(int memberId);
    Task<string> GenerateApplicationNo();
    Task ReviewAndUpdateStatus(
        int id,
        string? opinionBy,
        string? medicalCondition,
        decimal? estimatedExpenses,
        string? remarks,
        string? status,
        decimal? approvedAmount,
        string? rejectionReason,
        int reviewedBy);
}

using BurhaniGuards.Api.Contracts.Requests;
using BurhaniGuards.Api.Contracts.Responses;
using BurhaniGuards.Api.ViewModel;

namespace BurhaniGuards.Api.Services;

public interface IMedicalAssistanceService
{
    Task<MedicalAssistanceResponse> Create(CreateMedicalAssistanceRequest request, CurrentUserViewModel currentUser);
    Task<MedicalAssistanceResponse?> GetById(int id);
    Task<IEnumerable<MedicalAssistanceListResponse>> GetAll(string? status = null);
    Task<IEnumerable<MedicalAssistanceListResponse>> GetMyApplications(int memberId);
    Task<MedicalAssistanceResponse> Review(int id, ReviewMedicalAssistanceRequest request, CurrentUserViewModel adminUser);
}

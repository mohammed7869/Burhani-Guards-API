using Asp.Versioning;
using BurhaniGuards.Api.Constants;
using BurhaniGuards.Api.Contracts.Requests;
using BurhaniGuards.Api.Repositories;
using BurhaniGuards.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BurhaniGuards.Api.Controllers;

[Route("api/{v:apiVersion}/medical-assistance")]
[ApiController]
[ApiVersion("1.0")]
[Authorize]
public class MedicalAssistanceController : BaseController
{
    private readonly IMedicalAssistanceService _service;
    private readonly INotificationService _notificationService;
    private readonly IUserRepository _userRepository;

    public MedicalAssistanceController(
        IMedicalAssistanceService service,
        INotificationService notificationService,
        IUserRepository userRepository)
    {
        _service = service;
        _notificationService = notificationService;
        _userRepository = userRepository;
    }

    /// <summary>
    /// Submit a new Medical Assistance application (Member for self, or Resource Admin on behalf of any member).
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateMedicalAssistanceRequest request)
    {
        if (CurrentUser == null)
            return Unauthorized();

        try
        {
            var response = await _service.Create(request, CurrentUser);

            // 1. Notify all active Resource Admins (Admin Panel + Resource Admin Mobile App via SignalR/FCM)
            try
            {
                var adminIds = (await _userRepository.GetAdminUserIdsAsync())
                    .Distinct()
                    .ToList();

                if (adminIds.Count > 0)
                {
                    var submittedNote = CurrentUser.roles == MemberRank.ResourceAdmin
                        ? $" (submitted by {CurrentUser.fullName})"
                        : "";
                    await _notificationService.SendToUsersAsync(
                        adminIds,
                        "New Medical Assistance Application",
                        $"{response.ApplicantName} (ITS: {response.ApplicantItsId}, {response.ApplicantJamaat}) — {response.ApplicationNo} for patient {response.PatientName} (Est. ₹{response.EstimatedExpenses:N0}){submittedNote}.",
                        "medical_assistance",
                        response.Id.ToString());
                }
            }
            catch { /* Don't fail application submission if notification fails */ }

            // 2. Notify Applicant Member on submission (whether self-submitted or submitted on behalf by Admin)
            if (response.ApplicantMemberId > 0)
            {
                try
                {
                    var isSubmittedByAdminOnBehalf =
                        CurrentUser.roles == MemberRank.ResourceAdmin &&
                        response.ApplicantMemberId != CurrentUser.id;

                    var memberTitle = isSubmittedByAdminOnBehalf
                        ? "Medical Assistance Submitted"
                        : "Medical Assistance Application Submitted";

                    var memberBody = isSubmittedByAdminOnBehalf
                        ? $"A Medical Assistance application ({response.ApplicationNo}) for patient {response.PatientName} (Est. ₹{response.EstimatedExpenses:N0}) has been submitted on your behalf by {CurrentUser.fullName}."
                        : $"Your Medical Assistance application ({response.ApplicationNo}) for patient {response.PatientName} (Est. ₹{response.EstimatedExpenses:N0}) has been submitted and is pending review.";

                    await _notificationService.SendToUserAsync(
                        response.ApplicantMemberId,
                        memberTitle,
                        memberBody,
                        "medical_assistance",
                        response.Id.ToString());
                }
                catch { /* Don't fail submission if notification fails */ }
            }

            return Ok(response);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Get Medical Assistance applications (Resource Admin sees all; Members/Captains see their own).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? status = null)
    {
        if (CurrentUser == null)
            return Unauthorized();

        try
        {
            if (CurrentUser.roles == MemberRank.ResourceAdmin)
            {
                var all = await _service.GetAll(status);
                return Ok(all);
            }

            var mine = await _service.GetMyApplications(CurrentUser.id);
            return Ok(mine);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Get current logged-in user's Medical Assistance applications.
    /// </summary>
    [HttpGet("my-applications")]
    public async Task<IActionResult> GetMyApplications()
    {
        if (CurrentUser == null)
            return Unauthorized();

        try
        {
            var mine = await _service.GetMyApplications(CurrentUser.id);
            return Ok(mine);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Get single Medical Assistance application by ID.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        if (CurrentUser == null)
            return Unauthorized();

        try
        {
            var application = await _service.GetById(id);
            if (application == null)
                return NotFound(new { message = "Medical Assistance application not found" });

            if (CurrentUser.roles != MemberRank.ResourceAdmin && application.ApplicantMemberId != CurrentUser.id)
            {
                return Forbid("You do not have permission to view this application");
            }

            return Ok(application);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Resource Admin reviews/updates Medical Review & Recommendation (Section 2) and application status.
    /// </summary>
    [HttpPut("{id:int}/review")]
    public async Task<IActionResult> Review(int id, [FromBody] ReviewMedicalAssistanceRequest request)
    {
        if (CurrentUser == null)
            return Unauthorized();

        if (CurrentUser.roles != MemberRank.ResourceAdmin)
            return Forbid("Only Resource Admin can review Medical Assistance applications");

        try
        {
            var previous = await _service.GetById(id);
            if (previous == null)
                return NotFound(new { message = "Medical Assistance application not found" });

            var updated = await _service.Review(id, request, CurrentUser);

            var statusChangedToApproved =
                !string.Equals(previous.Status, "approved", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(updated.Status, "approved", StringComparison.OrdinalIgnoreCase);
            var statusChangedToRejected =
                !string.Equals(previous.Status, "rejected", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(updated.Status, "rejected", StringComparison.OrdinalIgnoreCase);

            // 1. Notify Applicant Member on review update / approval / rejection
            if (updated.ApplicantMemberId > 0)
            {
                try
                {
                    string memberTitle;
                    string memberBody;

                    if (statusChangedToApproved || string.Equals(updated.Status, "approved", StringComparison.OrdinalIgnoreCase))
                    {
                        memberTitle = "Medical Assistance Approved";
                        memberBody =
                            $"Your Medical Assistance application ({updated.ApplicationNo}) for {updated.PatientName} has been approved" +
                            (updated.ApprovedAmount.HasValue ? $" for ₹{updated.ApprovedAmount.Value:N0}." : ".");
                    }
                    else if (statusChangedToRejected || string.Equals(updated.Status, "rejected", StringComparison.OrdinalIgnoreCase))
                    {
                        memberTitle = "Medical Assistance Rejected";
                        memberBody =
                            $"Your Medical Assistance application ({updated.ApplicationNo}) for {updated.PatientName} was rejected" +
                            (!string.IsNullOrWhiteSpace(updated.RejectionReason) ? $". Reason: {updated.RejectionReason}" : ".");
                    }
                    else
                    {
                        memberTitle = "Medical Assistance Review Updated";
                        memberBody =
                            $"Medical review notes for your Medical Assistance application ({updated.ApplicationNo}) for {updated.PatientName} have been updated by {CurrentUser.fullName}.";
                    }

                    await _notificationService.SendToUserAsync(
                        updated.ApplicantMemberId,
                        memberTitle,
                        memberBody,
                        "medical_assistance",
                        id.ToString());
                }
                catch { /* Ignore notification error */ }
            }

            // 2. Notify all active Resource Admins (Admin Panel + Resource Admin Mobile App)
            try
            {
                var adminIds = (await _userRepository.GetAdminUserIdsAsync())
                    .Distinct()
                    .ToList();

                if (adminIds.Count > 0)
                {
                    string adminTitle;
                    string adminBody;

                    if (statusChangedToApproved || string.Equals(updated.Status, "approved", StringComparison.OrdinalIgnoreCase))
                    {
                        adminTitle = $"Medical Assistance Approved — {updated.ApplicationNo}";
                        adminBody =
                            $"{updated.ApplicantName} (ITS: {updated.ApplicantItsId}) for {updated.PatientName} was approved by {CurrentUser.fullName}" +
                            (updated.ApprovedAmount.HasValue ? $" for ₹{updated.ApprovedAmount.Value:N0}." : ".");
                    }
                    else if (statusChangedToRejected || string.Equals(updated.Status, "rejected", StringComparison.OrdinalIgnoreCase))
                    {
                        adminTitle = $"Medical Assistance Rejected — {updated.ApplicationNo}";
                        adminBody =
                            $"{updated.ApplicantName} (ITS: {updated.ApplicantItsId}) for {updated.PatientName} was rejected by {CurrentUser.fullName}" +
                            (!string.IsNullOrWhiteSpace(updated.RejectionReason) ? $". Reason: {updated.RejectionReason}" : ".");
                    }
                    else
                    {
                        adminTitle = $"Medical Assistance Review Updated — {updated.ApplicationNo}";
                        adminBody =
                            $"Medical review notes for {updated.ApplicationNo} ({updated.ApplicantName} / {updated.PatientName}) were updated by {CurrentUser.fullName}.";
                    }

                    await _notificationService.SendToUsersAsync(
                        adminIds,
                        adminTitle,
                        adminBody,
                        "medical_assistance",
                        id.ToString());
                }
            }
            catch { /* Ignore notification error */ }

            return Ok(updated);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}

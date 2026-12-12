using BurhaniGuards.Api.Contracts.Responses;
using Dapper;

namespace BurhaniGuards.Api.Repositories;

public class MedicalAssistanceRepository : IMedicalAssistanceRepository
{
    private readonly DapperContext _context;

    public MedicalAssistanceRepository(DapperContext context)
    {
        _context = context;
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
            try
            {
                istZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
            }
            catch (TimeZoneNotFoundException)
            {
                istZone = TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
            }
        }
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, istZone);
    }

    public async Task<int> Create(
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
        string submittedByRole)
    {
        const string sql = @"
            INSERT INTO medical_assistance (
                application_no, applicant_member_id, applicant_its_id,
                applicant_name, applicant_jamaat, applicant_jamaat_id,
                applicant_mobile, applicant_photo_url, application_date,
                patient_name, patient_age, aadhaar_no, address,
                occupation, house_type, shop_name, monthly_rent,
                family_members, earning_members, family_income,
                total_expenses, self_contribution, applied_other_society,
                opinion_by, medical_condition, estimated_expenses, remarks,
                terms_accepted, status, submitted_by_member_id, submitted_by_role,
                created_at, updated_at
            ) VALUES (
                @ApplicationNo, @ApplicantMemberId, @ApplicantItsId,
                @ApplicantName, @ApplicantJamaat, @ApplicantJamaatId,
                @ApplicantMobile, @ApplicantPhotoUrl, @ApplicationDate,
                @PatientName, @PatientAge, @AadhaarNo, @Address,
                @Occupation, @HouseType, @ShopName, @MonthlyRent,
                @FamilyMembers, @EarningMembers, @FamilyIncome,
                @TotalExpenses, @SelfContribution, @AppliedOtherSociety,
                @OpinionBy, @MedicalCondition, @EstimatedExpenses, @Remarks,
                @TermsAccepted, 'pending', @SubmittedByMemberId, @SubmittedByRole,
                @Now, @Now
            );
            SELECT LAST_INSERT_ID();
        ";

        var now = GetIstNow();
        using var connection = _context.CreateConnection();
        return await connection.ExecuteScalarAsync<int>(sql, new
        {
            ApplicationNo = applicationNo,
            ApplicantMemberId = applicantMemberId,
            ApplicantItsId = applicantItsId,
            ApplicantName = applicantName,
            ApplicantJamaat = applicantJamaat,
            ApplicantJamaatId = applicantJamaatId,
            ApplicantMobile = applicantMobile,
            ApplicantPhotoUrl = applicantPhotoUrl,
            ApplicationDate = applicationDate.Date,
            PatientName = patientName,
            PatientAge = patientAge,
            AadhaarNo = aadhaarNo,
            Address = address,
            Occupation = occupation,
            HouseType = houseType,
            ShopName = shopName,
            MonthlyRent = monthlyRent,
            FamilyMembers = familyMembers,
            EarningMembers = earningMembers,
            FamilyIncome = familyIncome,
            TotalExpenses = totalExpenses,
            SelfContribution = selfContribution,
            AppliedOtherSociety = appliedOtherSociety,
            OpinionBy = opinionBy,
            MedicalCondition = medicalCondition,
            EstimatedExpenses = estimatedExpenses,
            Remarks = remarks,
            TermsAccepted = termsAccepted,
            SubmittedByMemberId = submittedByMemberId,
            SubmittedByRole = submittedByRole,
            Now = now
        });
    }

    public async Task<MedicalAssistanceResponse?> GetById(int id)
    {
        const string sql = @"
            SELECT
                ma.id AS Id,
                ma.application_no AS ApplicationNo,
                ma.applicant_member_id AS ApplicantMemberId,
                ma.applicant_its_id AS ApplicantItsId,
                COALESCE(am.full_name, ma.applicant_name) AS ApplicantName,
                ma.applicant_jamaat AS ApplicantJamaat,
                COALESCE(ma.applicant_mobile, am.contact) AS ApplicantMobile,
                COALESCE(am.profile, ma.applicant_photo_url) AS ApplicantProfile,
                ma.application_date AS ApplicationDate,
                ma.patient_name AS PatientName,
                ma.patient_age AS PatientAge,
                ma.aadhaar_no AS AadhaarNo,
                ma.address AS Address,
                ma.occupation AS Occupation,
                ma.house_type AS HouseType,
                ma.shop_name AS ShopName,
                ma.monthly_rent AS MonthlyRent,
                ma.family_members AS FamilyMembers,
                ma.earning_members AS EarningMembers,
                ma.family_income AS FamilyIncome,
                ma.total_expenses AS TotalExpenses,
                ma.self_contribution AS SelfContribution,
                ma.applied_other_society AS AppliedOtherSociety,
                ma.opinion_by AS OpinionBy,
                ma.medical_condition AS MedicalCondition,
                ma.estimated_expenses AS EstimatedExpenses,
                ma.remarks AS Remarks,
                ma.terms_accepted AS TermsAccepted,
                ma.status AS Status,
                ma.approved_amount AS ApprovedAmount,
                ma.rejection_reason AS RejectionReason,
                ma.submitted_by_member_id AS SubmittedByMemberId,
                ma.submitted_by_role AS SubmittedByRole,
                sb.full_name AS SubmittedByName,
                ma.reviewed_by AS ReviewedBy,
                ma.reviewed_at AS ReviewedAt,
                ma.created_at AS CreatedAt,
                ma.updated_at AS UpdatedAt
            FROM medical_assistance ma
            LEFT JOIN members am ON am.id = ma.applicant_member_id
            LEFT JOIN members sb ON sb.id = ma.submitted_by_member_id
            WHERE ma.id = @Id
        ";

        using var connection = _context.CreateConnection();
        return await connection.QueryFirstOrDefaultAsync<MedicalAssistanceResponse>(sql, new { Id = id });
    }

    private const string ListSelectSql = @"
            SELECT
                ma.id AS Id,
                ma.application_no AS ApplicationNo,
                ma.applicant_member_id AS ApplicantMemberId,
                ma.applicant_its_id AS ApplicantItsId,
                COALESCE(am.full_name, ma.applicant_name) AS ApplicantName,
                ma.applicant_jamaat AS ApplicantJamaat,
                COALESCE(ma.applicant_mobile, am.contact) AS ApplicantMobile,
                COALESCE(am.profile, ma.applicant_photo_url) AS ApplicantProfile,
                ma.application_date AS ApplicationDate,
                ma.patient_name AS PatientName,
                ma.patient_age AS PatientAge,
                ma.medical_condition AS MedicalCondition,
                ma.estimated_expenses AS EstimatedExpenses,
                ma.approved_amount AS ApprovedAmount,
                ma.status AS Status,
                ma.submitted_by_role AS SubmittedByRole,
                ma.created_at AS CreatedAt
            FROM medical_assistance ma
            LEFT JOIN members am ON am.id = ma.applicant_member_id
        ";

    public async Task<IEnumerable<MedicalAssistanceListResponse>> GetAll(string? status = null)
    {
        var sql = ListSelectSql;
        if (!string.IsNullOrWhiteSpace(status))
        {
            sql += " WHERE ma.status = @Status";
        }
        sql += " ORDER BY ma.created_at DESC";

        using var connection = _context.CreateConnection();
        return await connection.QueryAsync<MedicalAssistanceListResponse>(sql, new { Status = status });
    }

    public async Task<IEnumerable<MedicalAssistanceListResponse>> GetByMemberId(int memberId)
    {
        var sql = ListSelectSql + " WHERE ma.applicant_member_id = @MemberId ORDER BY ma.created_at DESC";
        using var connection = _context.CreateConnection();
        return await connection.QueryAsync<MedicalAssistanceListResponse>(sql, new { MemberId = memberId });
    }

    public async Task<string> GenerateApplicationNo()
    {
        var today = GetIstNow().ToString("yyyyMMdd");
        var prefix = $"MA-{today}-";

        const string sql = @"
            SELECT application_no
            FROM medical_assistance
            WHERE application_no LIKE @PrefixPattern
            ORDER BY id DESC
            LIMIT 1
        ";

        using var connection = _context.CreateConnection();
        var lastAppNo = await connection.QueryFirstOrDefaultAsync<string?>(sql, new { PrefixPattern = $"{prefix}%" });

        int nextNumber = 1;
        if (!string.IsNullOrEmpty(lastAppNo) && lastAppNo.Length > prefix.Length)
        {
            if (int.TryParse(lastAppNo.Substring(prefix.Length), out int lastNum))
            {
                nextNumber = lastNum + 1;
            }
        }

        return $"{prefix}{nextNumber:D4}";
    }

    public async Task ReviewAndUpdateStatus(
        int id,
        string? opinionBy,
        string? medicalCondition,
        decimal? estimatedExpenses,
        string? remarks,
        string? status,
        decimal? approvedAmount,
        string? rejectionReason,
        int reviewedBy)
    {
        const string sql = @"
            UPDATE medical_assistance
            SET
                opinion_by = COALESCE(@OpinionBy, opinion_by),
                medical_condition = COALESCE(@MedicalCondition, medical_condition),
                estimated_expenses = COALESCE(@EstimatedExpenses, estimated_expenses),
                remarks = COALESCE(@Remarks, remarks),
                status = COALESCE(@Status, status),
                approved_amount = CASE WHEN @Status = 'approved' THEN @ApprovedAmount ELSE approved_amount END,
                rejection_reason = CASE WHEN @Status = 'rejected' THEN @RejectionReason ELSE rejection_reason END,
                reviewed_by = @ReviewedBy,
                reviewed_at = @Now,
                updated_at = @Now
            WHERE id = @Id
        ";

        using var connection = _context.CreateConnection();
        await connection.ExecuteAsync(sql, new
        {
            Id = id,
            OpinionBy = opinionBy,
            MedicalCondition = medicalCondition,
            EstimatedExpenses = estimatedExpenses,
            Remarks = remarks,
            Status = status,
            ApprovedAmount = approvedAmount,
            RejectionReason = rejectionReason,
            ReviewedBy = reviewedBy,
            Now = GetIstNow()
        });
    }
}

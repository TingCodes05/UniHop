using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Services;

public sealed class LostFoundService(
    UniHopDb db,
    LostFoundImageStore imageStore)
{
    private const string Open = "Open";
    private const string UnderReview = "Under Review";
    private const string Matched = "Matched";
    private const string Returned = "Returned";
    private const string Closed = "Closed";
    private const string Expired = "Expired";

    private const string Pending = "Pending";
    private const string Approved = "Approved";
    private const string Rejected = "Rejected";

    private const string Scheduled = "Scheduled";
    private const string Completed = "Completed";
    private const string Cancelled = "Cancelled";

    private static readonly string[] ValidCategories =
    [
        "Electronics",
        "Books & Stationery",
        "Clothing",
        "Accessories",
        "Keys",
        "Wallets & Cards",
        "Bags",
        "Other"
    ];

    // =====================================================
    // REPORT LIST
    // =====================================================

    public async Task<LostFoundIndexVm> GetIndexAsync(
        int userId,
        string? search = null,
        string? type = null,
        string? category = null,
        string? status = null,
        bool myReportsOnly = false,
        bool isAdmin = false)
    {
        await ExpireReportsAsync();

        IQueryable<LostFoundReport> query =
            db.LostFound.AsNoTracking();

        if (myReportsOnly)
        {
            query = query.Where(x => x.ReporterId == userId);
        }

        // Public listings hide archived records, but My Reports must retain
        // the owner's complete history, including Closed and Expired records.
        if (!isAdmin && !myReportsOnly)
        {
            query = query.Where(x =>
                x.Status != Closed &&
                x.Status != Expired);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string keyword = search.Trim();

            query = query.Where(x =>
                x.ItemName.Contains(keyword) ||
                x.Description.Contains(keyword) ||
                x.Location.Contains(keyword));
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            query = query.Where(x => x.Type == type);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(x => x.Category == category);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.Status == status);
        }

        var reports = await (
            from report in query
            join user in db.Users.AsNoTracking()
                on report.ReporterId equals user.Id
            orderby report.CreatedAt descending
            select new LostFoundReportItemVm
            {
                Id = report.Id,
                ReporterId = report.ReporterId,
                ReporterName = user.FullName,
                Type = report.Type,
                ItemName = report.ItemName,
                Category = report.Category,
                Description = report.Description,
                Location = report.Location,
                IncidentDate = report.IncidentDate,
                CreatedAt = report.CreatedAt,
                ExpiresAt = report.ExpiresAt,
                ClosedAt = report.ClosedAt,
                Status = report.Status,
                HasImage = report.ImageKey != null,
                IsOwner = report.ReporterId == userId,
                ClaimCount = db.LostFoundClaims.Count(
                    c => c.ReportId == report.Id)
            })
            .ToListAsync();

        return new LostFoundIndexVm
        {
            Reports = reports,
            Search = search,
            Type = type,
            Category = category,
            Status = status,
            MyReportsOnly = myReportsOnly,
            TotalReports = reports.Count,
            OpenReports = reports.Count(x =>
                x.Status == Open || x.Status == UnderReview),
            MyReports = reports.Count(x =>
                x.ReporterId == userId)
        };
    }

    // =====================================================
    // EXPORT REPORTS TO CSV
    // Admin:
    // - All Reports: export all reports.
    // - My Reports: export only the admin's own reports.
    //
    // Student / Driver:
    // - Always export own reports only.
    // =====================================================

    public async Task<byte[]> ExportReportsCsvAsync(
        int userId,
        string? search = null,
        string? type = null,
        string? category = null,
        string? status = null,
        bool isAdmin = false,
        bool myReportsOnly = false)
    {
        await ExpireReportsAsync();

        IQueryable<LostFoundReport> query =
            db.LostFound.AsNoTracking();

        // Non-admin users can only export their own reports.
        // Admin can choose between all reports and own reports.
        if (!isAdmin || myReportsOnly)
        {
            query = query.Where(x =>
                x.ReporterId == userId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string keyword = search.Trim();

            query = query.Where(x =>
                x.ItemName.Contains(keyword) ||
                x.Description.Contains(keyword) ||
                x.Location.Contains(keyword));
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            query = query.Where(x => x.Type == type);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(x => x.Category == category);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.Status == status);
        }

        var reports = await (
            from report in query
            join user in db.Users.AsNoTracking()
                on report.ReporterId equals user.Id
            orderby report.CreatedAt descending
            select new
            {
                report.Id,
                report.ReporterId,
                ReporterName = user.FullName,
                report.Type,
                report.ItemName,
                report.Category,
                report.Description,
                report.Location,
                report.IncidentDate,
                report.Status,
                report.CreatedAt,
                report.ExpiresAt,
                report.ClosedAt,
                ClaimCount = db.LostFoundClaims.Count(
                    c => c.ReportId == report.Id)
            })
            .ToListAsync();

        var csv = new StringBuilder();

        string[] headers =
        [
            "Report ID",
            "Reporter ID",
            "Reporter Name",
            "Report Type",
            "Item Name",
            "Category",
            "Description",
            "Location",
            "Incident Date",
            "Status",
            "Published Date",
            "Expiry Date",
            "Closed Date",
            "Claim Count"
        ];

        csv.AppendLine(
            string.Join(",", headers.Select(CsvEscape)));

        foreach (var report in reports)
        {
            string[] fields =
            [
                report.Id.ToString(
                    CultureInfo.InvariantCulture),

                report.ReporterId.ToString(
                    CultureInfo.InvariantCulture),

                report.ReporterName ?? "",
                report.Type ?? "",
                report.ItemName ?? "",
                report.Category ?? "",
                report.Description ?? "",
                report.Location ?? "",

                report.IncidentDate.ToString(
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture),

                report.Status ?? "",

                report.CreatedAt.ToString(
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture),

                FormatCsvDate(report.ExpiresAt),
                FormatCsvDate(report.ClosedAt),

                report.ClaimCount.ToString(
                    CultureInfo.InvariantCulture)
            ];

            csv.AppendLine(
                string.Join(",", fields.Select(CsvEscape)));
        }

        // UTF-8 BOM helps Microsoft Excel recognise UTF-8.
        var encoding = new UTF8Encoding(true);

        return encoding.GetPreamble()
            .Concat(encoding.GetBytes(csv.ToString()))
            .ToArray();
    }

    private static string FormatCsvDate(DateTime? date)
    {
        return date?.ToString(
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture) ?? "";
    }

    private static string CsvEscape(string? value)
    {
        value ??= "";

        // Excel may ignore leading whitespace before a formula marker.
        // Prefix the entire value when its first non-whitespace character
        // could cause the cell to be evaluated as a formula.
        int first = 0;
        while (first < value.Length && char.IsWhiteSpace(value[first]))
        {
            first++;
        }

        if (first < value.Length &&
            (value[first] == '=' || value[first] == '+' ||
             value[first] == '-' || value[first] == '@'))
        {
            value = "'" + value;
        }

        // Escape quotes and wrap every CSV field.
        return "\"" +
            value.Replace("\"", "\"\"") +
            "\"";
    }

    // =====================================================
    // REPORT DETAILS
    // =====================================================

    public async Task<LostFoundDetailsVm?> GetDetailsAsync(
        int reportId,
        int userId,
        bool isAdmin = false)
    {
        await ExpireReportsAsync();

        var report = await (
            from r in db.LostFound.AsNoTracking()
            join u in db.Users.AsNoTracking()
                on r.ReporterId equals u.Id
            where r.Id == reportId
            select new LostFoundReportItemVm
            {
                Id = r.Id,
                ReporterId = r.ReporterId,
                ReporterName = u.FullName,
                Type = r.Type,
                ItemName = r.ItemName,
                Category = r.Category,
                Description = r.Description,
                Location = r.Location,
                IncidentDate = r.IncidentDate,
                CreatedAt = r.CreatedAt,
                ExpiresAt = r.ExpiresAt,
                ClosedAt = r.ClosedAt,
                Status = r.Status,
                HasImage = r.ImageKey != null,
                IsOwner = r.ReporterId == userId,
                ClaimCount = db.LostFoundClaims.Count(
                    c => c.ReportId == r.Id)
            })
            .FirstOrDefaultAsync();

        if (report is null)
        {
            return null;
        }

        bool isOwner = report.ReporterId == userId;

        var claimsQuery =
            from c in db.LostFoundClaims.AsNoTracking()
            join u in db.Users.AsNoTracking()
                on c.ClaimantId equals u.Id
            join reviewer in db.Users.AsNoTracking()
                on c.ReviewedById equals reviewer.Id into reviewers
            from reviewer in reviewers.DefaultIfEmpty()
            where c.ReportId == reportId
            select new LostFoundClaimItemVm
            {
                Id = c.Id,
                ReportId = c.ReportId,
                ItemName = report.ItemName,
                ClaimantId = c.ClaimantId,
                ClaimantName = u.FullName,
                ClaimDetails = c.ClaimDetails,
                ProofDetails = c.ProofDetails,
                HasProofImage = !string.IsNullOrWhiteSpace(c.ProofImageKey),
                Status = c.Status,
                ReviewNote = c.ReviewNote,
                ReviewerName = reviewer == null
                    ? null
                    : reviewer.FullName,
                CreatedAt = c.CreatedAt,
                ReviewedAt = c.ReviewedAt,
                UpdatedAt = c.UpdatedAt,
                IsOwner = c.ClaimantId == userId
            };

        // Only the report owner, administrator and claimant
        // may see the claim records.
        var claims = isOwner || isAdmin
            ? await claimsQuery
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync()
            : await claimsQuery
                .Where(x => x.ClaimantId == userId)
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

        var activities = await (
            from a in db.LostFoundActivities.AsNoTracking()
            join u in db.Users.AsNoTracking()
                on a.ActorId equals u.Id
            where a.ReportId == reportId
            orderby a.CreatedAt descending
            select new LostFoundActivityItemVm
            {
                Id = a.Id,
                ReportId = a.ReportId,
                ClaimId = a.ClaimId,
                ActorName = u.FullName,
                Action = a.Action,
                Details = a.Details,
                CreatedAt = a.CreatedAt
            })
            .Take(50)
            .ToListAsync();

        var handover = await GetHandoverForReportAsync(
            reportId,
            userId,
            isAdmin);

        bool canClaim =
            !isOwner &&
            (report.Status == Open ||
             report.Status == UnderReview) &&
            !await db.LostFoundClaims.AnyAsync(c =>
                c.ReportId == reportId &&
                c.ClaimantId == userId &&
                c.Status != Rejected);

        return new LostFoundDetailsVm
        {
            Report = report,
            CanEdit = isOwner && report.Status == Open,
            CanDelete = isOwner && report.Status != Returned,
            CanClaim = canClaim,
            Claims = claims,
            Activities = activities,
            Handover = handover
        };
    }

    // =====================================================
    // CREATE REPORT
    // =====================================================

    public async Task<int> CreateReportAsync(
        int userId,
        LostFoundReportFormVm model)
    {
        ValidateReport(model);

        string? imageKey = null;
        if (model.Image is not null)
        {
            imageKey = await imageStore.SaveAsync(model.Image);
        }

        bool committed = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            DateTime now = DateTime.UtcNow;

            var report = new LostFoundReport
            {
                ReporterId = userId,
                Type = model.Type.Trim(),
                ItemName = model.ItemName.Trim(),
                Category = model.Category.Trim(),
                Description = model.Description?.Trim() ?? "",
                Location = model.Location.Trim(),
                IncidentDate = model.IncidentDate,
                Status = Open,
                ImageKey = imageKey,
                CreatedAt = now,
                ExpiresAt = now.AddDays(90)
            };

            db.LostFound.Add(report);
            await db.SaveChangesAsync();

            db.LostFoundActivities.Add(new LostFoundActivity
            {
                ReportId = report.Id,
                ActorId = userId,
                Action = "Report Created",
                Details = $"{report.Type} report created for {report.ItemName}.",
                CreatedAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            committed = true;
            return report.Id;
        }
        catch
        {
            if (!committed && imageKey is not null)
            {
                await imageStore.DeleteAsync(imageKey);
            }
            throw;
        }
    }

    // =====================================================
    // UPDATE REPORT
    // =====================================================

    public async Task<bool> UpdateReportAsync(
        int reportId,
        int userId,
        LostFoundReportFormVm model)
    {
        ValidateReport(model);

        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == reportId);
        if (report is null || report.ReporterId != userId || report.Status != Open)
        {
            return false;
        }

        string? oldImageKey = report.ImageKey;
        string? newImageKey = null;
        if (model.Image is not null)
        {
            newImageKey = await imageStore.SaveAsync(model.Image);
        }

        bool committed = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync();

            if (model.RemoveImage || newImageKey is not null)
            {
                report.ImageKey = newImageKey;
            }

            report.Type = model.Type.Trim();
            report.ItemName = model.ItemName.Trim();
            report.Category = model.Category.Trim();
            report.Description = model.Description?.Trim() ?? "";
            report.Location = model.Location.Trim();
            report.IncidentDate = model.IncidentDate;

            db.LostFoundActivities.Add(new LostFoundActivity
            {
                ReportId = report.Id,
                ActorId = userId,
                Action = "Report Updated",
                Details = "The report information was updated.",
                CreatedAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            committed = true;
        }
        catch
        {
            if (!committed && newImageKey is not null)
            {
                await imageStore.DeleteAsync(newImageKey);
            }
            throw;
        }

        // Delete the old file only after the database transaction commits.
        if (oldImageKey is not null && oldImageKey != report.ImageKey)
        {
            try { await imageStore.DeleteAsync(oldImageKey); }
            catch { /* The committed report remains valid; orphan cleanup can be retried. */ }
        }

        return true;
    }

    // =====================================================
    // CLOSE / ARCHIVE REPORT
    // =====================================================

    public async Task<bool> CloseReportAsync(
        int reportId,
        int userId,
        bool isAdmin = false)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == reportId);
        if (report is null || (!isAdmin && report.ReporterId != userId) ||
            report.Status == Returned || report.Status == Expired || report.Status == Closed)
        {
            return false;
        }

        report.Status = Closed;
        report.ClosedAt = DateTime.UtcNow;
        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id,
            ActorId = userId,
            Action = "Report Closed",
            Details = "The report was closed.",
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    // =====================================================
    // SUBMIT CLAIM
    // =====================================================

    public async Task<int> SubmitClaimAsync(
        int userId,
        LostFoundClaimCreateVm model)
    {
        if (string.IsNullOrWhiteSpace(model.ClaimDetails) ||
            model.ClaimDetails.Trim().Length < 10 || model.ClaimDetails.Length > 1000)
            throw new InvalidOperationException("Please provide claim details between 10 and 1000 characters.");

        if (model.ProofDetails?.Length > 1000)
            throw new InvalidOperationException("Proof details cannot exceed 1000 characters.");

        // Expire overdue reports before accepting a new claim.
        await ExpireReportsAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == model.ReportId);
        if (report is null || report.ReporterId == userId ||
            (report.Status != Open && report.Status != UnderReview) ||
            (report.ExpiresAt.HasValue && report.ExpiresAt.Value <= DateTime.UtcNow))
            throw new InvalidOperationException("This report is not available for claiming.");

        bool existingClaim = await db.LostFoundClaims.AnyAsync(c =>
            c.ReportId == model.ReportId && c.ClaimantId == userId && c.Status != Rejected);
        if (existingClaim)
            throw new InvalidOperationException("You have already submitted a claim for this report.");

        string? proofImageKey = null;
        if (model.ProofImage is not null)
        {
            if (model.ProofImage.Length <= 0 || model.ProofImage.Length > LostFoundImageStore.MaxUploadBytes)
                throw new InvalidOperationException("The proof photo must be greater than 0 bytes and must not exceed 5 MB.");
            proofImageKey = await imageStore.SaveAsync(model.ProofImage);
        }

        try
        {
            var claim = new LostFoundClaim
            {
                ReportId = report.Id,
                ClaimantId = userId,
                ClaimDetails = model.ClaimDetails.Trim(),
                ProofDetails = model.ProofDetails?.Trim(),
                ProofImageKey = proofImageKey,
                Status = Pending,
                CreatedAt = DateTime.UtcNow
            };

            db.LostFoundClaims.Add(claim);
            report.Status = UnderReview;
            await db.SaveChangesAsync();

            db.LostFoundActivities.Add(new LostFoundActivity
            {
                ReportId = report.Id,
                ClaimId = claim.Id,
                ActorId = userId,
                Action = "Claim Submitted",
                Details = proofImageKey is null
                    ? "A new claim was submitted for review."
                    : "A new claim with a proof photo was submitted for review.",
                CreatedAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return claim.Id;
        }
        catch
        {
            if (proofImageKey is not null)
                await imageStore.DeleteAsync(proofImageKey);
            throw;
        }
    }

    // =====================================================
    // MY CLAIMS
    // =====================================================

    public async Task<List<LostFoundClaimItemVm>> GetMyClaimsAsync(
        int userId)
    {
        return await (
            from c in db.LostFoundClaims.AsNoTracking()
            join r in db.LostFound.AsNoTracking()
                on c.ReportId equals r.Id
            join u in db.Users.AsNoTracking()
                on c.ClaimantId equals u.Id
            where c.ClaimantId == userId
            orderby c.CreatedAt descending
            select new LostFoundClaimItemVm
            {
                Id = c.Id,
                ReportId = c.ReportId,
                ItemName = r.ItemName,
                ClaimantId = c.ClaimantId,
                ClaimantName = u.FullName,
                ClaimDetails = c.ClaimDetails,
                ProofDetails = c.ProofDetails,
                HasProofImage = !string.IsNullOrWhiteSpace(c.ProofImageKey),
                Status = c.Status,
                ReviewNote = c.ReviewNote,
                CreatedAt = c.CreatedAt,
                ReviewedAt = c.ReviewedAt,
                UpdatedAt = c.UpdatedAt,
                IsOwner = true
            })
            .ToListAsync();
    }

    // =====================================================
    // ADMIN: ALL CLAIMS
    // =====================================================

    public async Task<List<LostFoundClaimItemVm>> GetAllClaimsAsync(
        string? status = null)
    {
        var query =
            from c in db.LostFoundClaims.AsNoTracking()
            join r in db.LostFound.AsNoTracking()
                on c.ReportId equals r.Id
            join u in db.Users.AsNoTracking()
                on c.ClaimantId equals u.Id
            orderby c.CreatedAt descending
            select new LostFoundClaimItemVm
            {
                Id = c.Id,
                ReportId = c.ReportId,
                ItemName = r.ItemName,
                ClaimantId = c.ClaimantId,
                ClaimantName = u.FullName,
                ClaimDetails = c.ClaimDetails,
                ProofDetails = c.ProofDetails,
                HasProofImage = !string.IsNullOrWhiteSpace(c.ProofImageKey),
                Status = c.Status,
                ReviewNote = c.ReviewNote,
                CreatedAt = c.CreatedAt,
                ReviewedAt = c.ReviewedAt,
                UpdatedAt = c.UpdatedAt
            };

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.Status == status);
        }

        return await query.ToListAsync();
    }

    // =====================================================
    // ADMIN: REVIEW CLAIM
    // =====================================================

    public async Task<bool> ReviewClaimAsync(
        int claimId,
        int adminId,
        LostFoundClaimReviewVm model)
    {
        if (model.Status != Approved &&
            model.Status != Rejected)
        {
            throw new InvalidOperationException(
                "The claim decision must be Approved or Rejected.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync();

        var claim = await db.LostFoundClaims.FirstOrDefaultAsync(
            x => x.Id == claimId);

        if (claim is null || claim.Status != Pending)
        {
            return false;
        }

        var report = await db.LostFound.FirstOrDefaultAsync(
            x => x.Id == claim.ReportId);

        if (report is null ||
            report.Status == Closed ||
            report.Status == Expired ||
            report.Status == Returned)
        {
            return false;
        }

        if (model.Status == Approved)
        {
            bool anotherApprovedClaim =
                await db.LostFoundClaims.AnyAsync(c =>
                    c.ReportId == claim.ReportId &&
                    c.Id != claim.Id &&
                    c.Status == Approved);

            if (anotherApprovedClaim)
            {
                throw new InvalidOperationException(
                    "Another claim has already been approved for this report.");
            }

            bool activeHandover =
                await db.LostFoundHandovers.AnyAsync(h =>
                    h.ReportId == claim.ReportId &&
                    (h.Status == Scheduled ||
                     h.Status == Completed));

            if (activeHandover)
            {
                throw new InvalidOperationException(
                    "A handover has already been scheduled or completed.");
            }

            report.Status = Matched;

            // Once one claim is approved, close other pending claims so that
            // they cannot remain indefinitely awaiting an administrator.
            var otherPendingClaims = await db.LostFoundClaims
                .Where(c => c.ReportId == claim.ReportId &&
                            c.Id != claim.Id &&
                            c.Status == Pending)
                .ToListAsync();

            foreach (var otherClaim in otherPendingClaims)
            {
                otherClaim.Status = Rejected;
                otherClaim.ReviewedById = adminId;
                otherClaim.ReviewNote =
                    "This report has been matched with another claimant.";
                otherClaim.ReviewedAt = DateTime.UtcNow;
                otherClaim.UpdatedAt = DateTime.UtcNow;
            }
        }

        claim.Status = model.Status;
        claim.ReviewedById = adminId;
        claim.ReviewNote = model.ReviewNote?.Trim();
        claim.ReviewedAt = DateTime.UtcNow;
        claim.UpdatedAt = DateTime.UtcNow;

        // If every claim has now been rejected, make the report available
        // again so another genuine claimant can submit a new claim.
        if (model.Status == Rejected && report.Status == UnderReview)
        {
            bool anotherActiveClaim = await db.LostFoundClaims.AnyAsync(c =>
                c.ReportId == report.Id &&
                c.Id != claim.Id &&
                (c.Status == Pending || c.Status == Approved));

            if (!anotherActiveClaim)
            {
                report.Status = Open;
            }
        }

        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id,
            ClaimId = claim.Id,
            ActorId = adminId,
            Action = model.Status == Approved ? "Claim Approved" : "Claim Rejected",
            Details = claim.ReviewNote,
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    // =====================================================
    // SCHEDULE HANDOVER
    // =====================================================

    public async Task<int> ScheduleHandoverAsync(
        int claimId,
        int adminId,
        LostFoundHandoverScheduleVm model)
    {
        if (string.IsNullOrWhiteSpace(model.Location) || model.Location.Trim().Length > 200)
            throw new InvalidOperationException("Please provide a valid handover location.");
        if (model.Notes?.Length > 600)
            throw new InvalidOperationException("Handover notes cannot exceed 600 characters.");
        if (model.ScheduledAt <= DateTime.Now)
            throw new InvalidOperationException("The handover time must be in the future.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        var claim = await db.LostFoundClaims.FirstOrDefaultAsync(x => x.Id == claimId);
        if (claim is null || claim.Status != Approved)
            throw new InvalidOperationException("Only approved claims can have a handover scheduled.");

        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == claim.ReportId);
        if (report is null || report.Status != Matched)
            throw new InvalidOperationException("This report is not ready for handover.");

        bool activeHandover = await db.LostFoundHandovers.AnyAsync(h =>
            h.ReportId == report.Id && (h.Status == Scheduled || h.Status == Completed));
        if (activeHandover)
            throw new InvalidOperationException("A handover already exists for this report.");

        var handover = await db.LostFoundHandovers
            .FirstOrDefaultAsync(h => h.ClaimId == claim.Id);

        if (handover is not null && handover.Status != Cancelled)
            throw new InvalidOperationException("This claim already has a handover record that cannot be rescheduled.");

        DateTime now = DateTime.UtcNow;
        if (handover is null)
        {
            handover = new LostFoundHandover
            {
                ReportId = report.Id,
                ClaimId = claim.Id,
                CreatedAt = now
            };
            db.LostFoundHandovers.Add(handover);
        }

        handover.ReportId = report.Id;
        handover.ScheduledAt = model.ScheduledAt;
        handover.Location = model.Location.Trim();
        handover.Notes = model.Notes?.Trim();
        handover.Status = Scheduled;
        handover.ReporterConfirmedAt = null;
        handover.ClaimantConfirmedAt = null;
        handover.CompletedAt = null;
        handover.UpdatedAt = now;

        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id,
            ClaimId = claim.Id,
            ActorId = adminId,
            Action = "Handover Scheduled",
            Details = $"Handover scheduled at {handover.Location}.",
            CreatedAt = now
        });

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return handover.Id;
    }

    // =====================================================
    // CONFIRM HANDOVER
    // Reporter and claimant must both confirm.
    // =====================================================

    public async Task<bool> ConfirmHandoverAsync(
        int handoverId,
        int userId)
    {
        await using var transaction =
            await db.Database.BeginTransactionAsync();

        var handover = await db.LostFoundHandovers.FirstOrDefaultAsync(
            x => x.Id == handoverId);

        if (handover is null || handover.Status != Scheduled)
        {
            return false;
        }

        var report = await db.LostFound.FirstOrDefaultAsync(
            x => x.Id == handover.ReportId);

        var claim = await db.LostFoundClaims.FirstOrDefaultAsync(
            x => x.Id == handover.ClaimId);

        if (report is null || claim is null)
        {
            return false;
        }

        DateTime now = DateTime.UtcNow;

        if (userId == report.ReporterId)
        {
            if (handover.ReporterConfirmedAt is not null)
            {
                return false;
            }

            handover.ReporterConfirmedAt = now;
        }
        else if (userId == claim.ClaimantId)
        {
            if (handover.ClaimantConfirmedAt is not null)
            {
                return false;
            }

            handover.ClaimantConfirmedAt = now;
        }
        else
        {
            return false;
        }

        handover.UpdatedAt = now;

        string action = "Handover Confirmation";
        string details = "One party confirmed the handover.";

        if (handover.ReporterConfirmedAt is not null &&
            handover.ClaimantConfirmedAt is not null)
        {
            handover.Status = Completed;
            handover.CompletedAt = now;

            report.Status = Returned;
            report.ClosedAt = now;

            details =
                "Both parties confirmed. The item handover is complete.";

            action = "Handover Completed";
        }

        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id,
            ClaimId = claim.Id,
            ActorId = userId,
            Action = action,
            Details = details,
            CreatedAt = now
        });

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return true;
    }

    // =====================================================
    // CANCEL HANDOVER
    // =====================================================

    public async Task<bool> CancelHandoverAsync(
        int handoverId,
        int adminId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var handover = await db.LostFoundHandovers.FirstOrDefaultAsync(x => x.Id == handoverId);
        if (handover is null || handover.Status != Scheduled)
            return false;

        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == handover.ReportId);
        if (report is null)
            return false;

        DateTime now = DateTime.UtcNow;
        handover.Status = Cancelled;
        handover.UpdatedAt = now;
        report.Status = Matched;

        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id,
            ClaimId = handover.ClaimId,
            ActorId = adminId,
            Action = "Handover Cancelled",
            Details = "The scheduled handover was cancelled by an administrator.",
            CreatedAt = now
        });

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    // =====================================================
    // GET HANDOVER DETAILS
    // =====================================================

    private async Task<LostFoundHandoverItemVm?> GetHandoverForReportAsync(
        int reportId,
        int userId,
        bool isAdmin)
    {
        var handover = await (
            from h in db.LostFoundHandovers.AsNoTracking()
            join r in db.LostFound.AsNoTracking()
                on h.ReportId equals r.Id
            join c in db.LostFoundClaims.AsNoTracking()
                on h.ClaimId equals c.Id
            join reporter in db.Users.AsNoTracking()
                on r.ReporterId equals reporter.Id
            join claimant in db.Users.AsNoTracking()
                on c.ClaimantId equals claimant.Id
            where h.ReportId == reportId
            orderby h.CreatedAt descending
            select new LostFoundHandoverItemVm
            {
                Id = h.Id,
                ReportId = h.ReportId,
                ClaimId = h.ClaimId,
                ItemName = r.ItemName,
                ReporterName = reporter.FullName,
                ClaimantName = claimant.FullName,
                ScheduledAt = h.ScheduledAt,
                Location = h.Location,
                Notes = h.Notes,
                Status = h.Status,
                ReporterConfirmedAt = h.ReporterConfirmedAt,
                ClaimantConfirmedAt = h.ClaimantConfirmedAt,
                CompletedAt = h.CompletedAt,
                CanConfirm =
                    h.Status == Scheduled &&
                    (r.ReporterId == userId ||
                     c.ClaimantId == userId)
            })
            .FirstOrDefaultAsync();

        if (handover is null)
        {
            return null;
        }

        return handover;
    }

    // =====================================================
    // PRIVATE IMAGE ACCESS
    // =====================================================

    public async Task<(byte[]? Data, string? ContentType)> GetImageAsync(
        int reportId)
    {
        string? imageKey = await db.LostFound
            .AsNoTracking()
            .Where(x => x.Id == reportId)
            .Select(x => x.ImageKey)
            .FirstOrDefaultAsync();

        return await imageStore.GetAsync(imageKey);
    }

    /// <summary>
    /// Returns a claim proof photo only to the claimant, the report owner,
    /// or an administrator. A claim ID alone never grants image access.
    /// </summary>
    public async Task<(byte[]? Data, string? ContentType)> GetClaimProofImageAsync(
        int claimId,
        int requesterId,
        bool isAdmin = false)
    {
        var access = await (
            from claim in db.LostFoundClaims.AsNoTracking()
            join report in db.LostFound.AsNoTracking()
                on claim.ReportId equals report.Id
            where claim.Id == claimId
            select new
            {
                claim.ProofImageKey,
                claim.ClaimantId,
                report.ReporterId
            })
            .FirstOrDefaultAsync();

        if (access is null ||
            (!isAdmin &&
             access.ClaimantId != requesterId &&
             access.ReporterId != requesterId))
        {
            return (null, null);
        }

        return await imageStore.GetAsync(access.ProofImageKey);
    }

    // =====================================================
    // EXPIRE OLD REPORTS
    // =====================================================

    public async Task ExpireReportsAsync()
    {
        DateTime now = DateTime.UtcNow;

        var expiredReports = await db.LostFound
            .Where(x =>
                x.ExpiresAt != null &&
                x.ExpiresAt <= now &&
                (x.Status == Open ||
                 x.Status == UnderReview))
            .ToListAsync();

        if (expiredReports.Count == 0)
        {
            return;
        }

        foreach (var report in expiredReports)
        {
            report.Status = Expired;
            report.ClosedAt = now;
        }

        await db.SaveChangesAsync();
    }

    // =====================================================
    // ACTIVITY LOG
    // =====================================================

    private async Task AddActivityAsync(
        int reportId,
        int? claimId,
        int actorId,
        string action,
        string? details)
    {
        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = reportId,
            ClaimId = claimId,
            ActorId = actorId,
            Action = action,
            Details = details,
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();
    }

    // =====================================================
    // VALIDATION
    // =====================================================

    private static void ValidateReport(
        LostFoundReportFormVm model)
    {
        if (model.Type?.Trim() != "Lost" &&
            model.Type?.Trim() != "Found")
        {
            throw new InvalidOperationException(
                "Report type must be Lost or Found.");
        }

        if (string.IsNullOrWhiteSpace(model.ItemName) ||
            model.ItemName.Trim().Length > 100)
        {
            throw new InvalidOperationException(
                "Please enter an item name of up to 100 characters.");
        }

        if (string.IsNullOrWhiteSpace(model.Category) ||
            !ValidCategories.Contains(model.Category.Trim(), StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                "Please select a valid item category.");
        }

        if (model.Description?.Length > 600)
        {
            throw new InvalidOperationException(
                "Description cannot exceed 600 characters.");
        }

        if (string.IsNullOrWhiteSpace(model.Location) ||
            model.Location.Trim().Length > 140)
        {
            throw new InvalidOperationException(
                "Please enter a location of up to 140 characters.");
        }

        if (model.IncidentDate.Date > DateTime.Today)
        {
            throw new InvalidOperationException(
                "Incident date cannot be in the future.");
        }

        if (model.Image is not null &&
            model.Image.Length > LostFoundImageStore.MaxUploadBytes)
        {
            throw new InvalidOperationException(
                "Image size cannot exceed 5 MB.");
        }
    }
}
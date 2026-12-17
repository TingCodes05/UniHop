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

    public static bool OppositeRoles(string? first, string? second) =>
        (first == "Driver" && second == "Passenger") ||
        (first == "Passenger" && second == "Driver");

    public async Task<bool> CanInteractAsync(int reporterId, int userId)
    {
        if (reporterId == userId) return false;
        var roles = await db.Users.AsNoTracking()
            .Where(u => u.Id == reporterId || u.Id == userId)
            .Select(u => new { u.Id, u.Role }).ToListAsync();
        return OppositeRoles(roles.FirstOrDefault(u => u.Id == reporterId)?.Role,
            roles.FirstOrDefault(u => u.Id == userId)?.Role);
    }

    public async Task<List<LostFoundChatItemVm>> GetChatsAsync(int userId, bool isAdmin, int? reportId = null)
    {
        int filterId = reportId.GetValueOrDefault();
        bool filterReport = reportId.HasValue;
        return await (
            from recovery in db.LostFoundRecoveries.AsNoTracking()
            join report in db.LostFound.AsNoTracking() on recovery.ReportId equals report.Id
            join finder in db.Users.AsNoTracking() on recovery.FinderId equals finder.Id
            join owner in db.Users.AsNoTracking() on recovery.OwnerId equals owner.Id
            where (isAdmin || recovery.FinderId == userId || recovery.OwnerId == userId)
                && (!filterReport || recovery.ReportId == filterId)
            orderby recovery.CreatedAt descending
            select new LostFoundChatItemVm
            {
                RecoveryId = recovery.Id, ReportId = report.Id,
                ItemName = report.ItemName, Category = report.Category,
                RecoveryStatus = recovery.Status == "Pending" &&
                    (report.Status == Closed || report.Status == Expired || report.Status == Returned)
                    ? report.Status : recovery.Status,
                CreatedAt = recovery.CreatedAt, ReportStatus = report.Status,
                FinderName = finder.FullName, FinderRole = finder.Role,
                OwnerName = owner.FullName, OwnerRole = owner.Role,
                FinderConfirmedAt = recovery.FinderConfirmedAt,
                OwnerConfirmedAt = recovery.OwnerConfirmedAt,
                OtherPartyName = recovery.FinderId == userId ? owner.FullName : finder.FullName,
                CurrentUserRole = isAdmin ? "Observer" : recovery.FinderId == userId ? "Finder" : "Owner"
            }).ToListAsync();
    }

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
                ((isAdmin || x.ReporterId == userId) && x.Location.Contains(keyword)));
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
                ReporterRole = user.Role,
                Type = report.Type,
                ItemName = report.ItemName,
                Category = report.Category,
                Description = report.Description,
                Location = (isAdmin || report.ReporterId == userId) ? report.Location : "",
                IncidentDate = (isAdmin || report.ReporterId == userId) ? report.IncidentDate : default(DateTime),
                CanViewVerificationDetails = isAdmin || report.ReporterId == userId,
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
                ReporterRole = u.Role,
                Type = r.Type,
                ItemName = r.ItemName,
                Category = r.Category,
                Description = r.Description,
                Location = (isAdmin || r.ReporterId == userId) ? r.Location : "",
                IncidentDate = (isAdmin || r.ReporterId == userId) ? r.IncidentDate : default(DateTime),
                CanViewVerificationDetails = isAdmin || r.ReporterId == userId,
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
                RecoveryId = db.LostFoundRecoveries.Where(x => x.ReportId == c.ReportId &&
                    (report.Type == "Found" ? x.FinderId == report.ReporterId && x.OwnerId == c.ClaimantId
                        : x.FinderId == c.ClaimantId && x.OwnerId == report.ReporterId))
                    .Select(x => (int?)x.Id).FirstOrDefault(),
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
            where a.ReportId == reportId && (isAdmin || isOwner)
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

        bool canInteract = !isAdmin && !isOwner &&
            (report.Status == Open || report.Status == UnderReview) &&
            await CanInteractAsync(report.ReporterId, userId) &&
            !await db.LostFoundRecoveries.AnyAsync(c => c.ReportId == reportId &&
                (c.FinderId == userId || c.OwnerId == userId));
        bool canClaim = canInteract && report.Type == "Found" &&
            !await db.LostFoundClaims.AnyAsync(c => c.ReportId == reportId && c.ClaimantId == userId);
        bool canFind = canInteract && report.Type == "Lost";
        var chats = await GetChatsAsync(userId, isAdmin, reportId);

        return new LostFoundDetailsVm
        {
            Report = report,
            CanEdit = !isAdmin && isOwner && report.Status == Open,
            CanDelete = !isAdmin && isOwner && report.Status is not ("Returned" or "Closed" or "Expired"),
            CanClaim = canClaim,
            CanFind = canFind,
            Chats = chats,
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

        if (report.Type != model.Type.Trim() &&
            await db.LostFoundRecoveries.AnyAsync(x => x.ReportId == reportId))
            throw new InvalidOperationException("The report type cannot be changed after a recovery conversation exists.");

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
        int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == reportId);
        if (report is null || report.ReporterId != userId ||
            report.Status == Returned || report.Status == Expired || report.Status == Closed)
        {
            return false;
        }

        report.Status = Closed;
        report.ClosedAt = DateTime.UtcNow;
        var openChats = await db.LostFoundRecoveries.Where(x => x.ReportId == reportId && x.Status == Pending).ToListAsync();
        foreach (var chat in openChats) chat.Status = Cancelled;
        var openClaims = await db.LostFoundClaims.Where(x => x.ReportId == reportId && (x.Status == Pending || x.Status == Approved)).ToListAsync();
        foreach (var claim in openClaims) { claim.Status = Cancelled; claim.UpdatedAt = DateTime.UtcNow; }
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
            model.ClaimDetails.Trim().Length < 10 || model.ClaimDetails.Length > 750)
            throw new InvalidOperationException("Please provide claim details between 10 and 750 characters.");

        if (!model.ClaimedIncidentDate.HasValue ||
            model.ClaimedIncidentDate.Value.Date > DateTime.Today ||
            model.ClaimedIncidentDate.Value.Date == DateTime.MinValue.Date)
            throw new InvalidOperationException("Enter a valid approximate incident date that is not in the future.");

        if (string.IsNullOrWhiteSpace(model.ClaimedLocation) || model.ClaimedLocation.Trim().Length > 140)
            throw new InvalidOperationException("Enter an incident location of up to 140 characters.");

        if (model.ProofDetails?.Length > 1000)
            throw new InvalidOperationException("Proof details cannot exceed 1000 characters.");

        // Expire overdue reports before accepting a new claim.
        await ExpireReportsAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == model.ReportId);
        if (report is null || report.Type != "Found" || report.ReporterId == userId ||
            !await CanInteractAsync(report.ReporterId, userId) ||
            (report.Status != Open && report.Status != UnderReview) ||
            (report.ExpiresAt.HasValue && report.ExpiresAt.Value <= DateTime.UtcNow))
            throw new InvalidOperationException("This report is not available for claiming.");

        bool existingClaim = await db.LostFoundClaims.AnyAsync(c =>
            c.ReportId == model.ReportId && c.ClaimantId == userId);
        if (existingClaim || await db.LostFoundRecoveries.AnyAsync(x => x.ReportId == report.Id &&
                x.FinderId == report.ReporterId && x.OwnerId == userId))
            throw new InvalidOperationException("You already have a claim or conversation for this report.");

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
                ClaimDetails = $"Claimed date: {model.ClaimedIncidentDate.Value:yyyy-MM-dd}\nClaimed location: {model.ClaimedLocation.Trim()}\nExplanation: {model.ClaimDetails.Trim()}",
                ProofDetails = model.ProofDetails?.Trim(),
                ProofImageKey = proofImageKey,
                Status = Pending,
                CreatedAt = DateTime.UtcNow
            };

            db.LostFoundClaims.Add(claim);
            var recovery = new LostFoundRecovery
            {
                ReportId = report.Id,
                FinderId = report.ReporterId,
                OwnerId = userId,
                ProofImageKey = proofImageKey ?? "",
                Status = Pending,
                CreatedAt = claim.CreatedAt
            };
            db.LostFoundRecoveries.Add(recovery);
            report.Status = UnderReview;
            await db.SaveChangesAsync();

            db.LostFoundActivities.Add(new LostFoundActivity
            {
                ReportId = report.Id,
                ClaimId = claim.Id,
                ActorId = userId,
                Action = "Claim Submitted",
                Details = proofImageKey is null
                    ? "A direct claim conversation was opened."
                    : "A direct claim conversation was opened with proof photo.",
                CreatedAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return recovery.Id;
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
                RecoveryId = db.LostFoundRecoveries.Where(x => x.ReportId == c.ReportId &&
                    (r.Type == "Found" ? x.FinderId == r.ReporterId && x.OwnerId == c.ClaimantId
                        : x.FinderId == c.ClaimantId && x.OwnerId == r.ReporterId))
                    .Select(x => (int?)x.Id).FirstOrDefault(),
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
                RecoveryId = db.LostFoundRecoveries.Where(x => x.ReportId == c.ReportId &&
                    (r.Type == "Found" ? x.FinderId == r.ReporterId && x.OwnerId == c.ClaimantId
                        : x.FinderId == c.ClaimantId && x.OwnerId == r.ReporterId))
                    .Select(x => (int?)x.Id).FirstOrDefault(),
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
    // LEGACY HANDOVER CONFIRMATION (existing records only)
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

        if (report is null || claim is null || report.Status != Matched ||
            !await CanInteractAsync(report.ReporterId, claim.ClaimantId))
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
    // LEGACY HANDOVER DISPLAY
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
            where h.ReportId == reportId && (isAdmin || r.ReporterId == userId || c.ClaimantId == userId)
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
                    !isAdmin && h.Status == Scheduled &&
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

        var expiredIds = expiredReports.Select(x => x.Id).ToList();
        foreach (var report in expiredReports)
        {
            report.Status = Expired;
            report.ClosedAt = now;
        }
        var chats = await db.LostFoundRecoveries.Where(x => expiredIds.Contains(x.ReportId) && x.Status == Pending).ToListAsync();
        foreach (var chat in chats) chat.Status = Expired;
        var claims = await db.LostFoundClaims.Where(x => expiredIds.Contains(x.ReportId) && x.Status == Pending).ToListAsync();
        foreach (var claim in claims) { claim.Status = Expired; claim.UpdatedAt = now; }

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
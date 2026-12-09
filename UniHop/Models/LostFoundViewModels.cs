using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace UniHop.Models;

// =====================================================
// LOST & FOUND REPORT FORM
// Used when creating or editing a Lost & Found report.
// =====================================================

public class LostFoundReportFormVm
{
    public int Id { get; set; }

    [Required]
    public string Type { get; set; } = "Lost";

    [Required]
    [StringLength(100)]
    public string ItemName { get; set; } = "";

    [Required]
    public string Category { get; set; } = "Other";

    [StringLength(600)]
    public string Description { get; set; } = "";

    [Required]
    [StringLength(140)]
    public string Location { get; set; } = "";

    [Required]
    [DataType(DataType.Date)]
    public DateTime IncidentDate { get; set; } = DateTime.Today;

    public IFormFile? Image { get; set; }

    public bool RemoveImage { get; set; }
}


// =====================================================
// LOST & FOUND REPORT LIST
// Used for search, filtering and displaying reports.
// =====================================================

public class LostFoundIndexVm
{
    public List<LostFoundReportItemVm> Reports { get; set; } = [];

    public string? Search { get; set; }

    public string? Type { get; set; }

    public string? Category { get; set; }

    public string? Status { get; set; }

    public bool MyReportsOnly { get; set; }

    public int TotalReports { get; set; }

    public int OpenReports { get; set; }

    public int MyReports { get; set; }
}


// =====================================================
// REPORT ITEM
// =====================================================

public class LostFoundReportItemVm
{
    public int Id { get; set; }

    public int ReporterId { get; set; }

    public string ReporterName { get; set; } = "";

    public string Type { get; set; } = "";

    public string ItemName { get; set; } = "";

    public string Category { get; set; } = "";

    public string Description { get; set; } = "";

    public string Location { get; set; } = "";

    public DateTime IncidentDate { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ExpiresAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public string Status { get; set; } = "";

    public bool HasImage { get; set; }

    public bool IsOwner { get; set; }

    public int ClaimCount { get; set; }
}


// =====================================================
// REPORT DETAILS
// =====================================================

public class LostFoundDetailsVm
{
    public LostFoundReportItemVm Report { get; set; } = new();

    public bool CanEdit { get; set; }

    public bool CanDelete { get; set; }

    public bool CanClaim { get; set; }

    public List<LostFoundClaimItemVm> Claims { get; set; } = [];

    public List<LostFoundActivityItemVm> Activities { get; set; } = [];

    public LostFoundHandoverItemVm? Handover { get; set; }
}


// =====================================================
// CLAIM SUBMISSION
// =====================================================

public class LostFoundClaimCreateVm
{
    public int ReportId { get; set; }

    [Required]
    [StringLength(1000, MinimumLength = 10)]
    public string ClaimDetails { get; set; } = "";

    [StringLength(1000)]
    public string? ProofDetails { get; set; }

    // Optional photo supporting the ownership claim.
    // The service validates file size and actual image format.
    public IFormFile? ProofImage { get; set; }
}


// =====================================================
// CLAIM LIST ITEM
// =====================================================

public class LostFoundClaimItemVm
{
    public int Id { get; set; }

    public int ReportId { get; set; }

    public string ItemName { get; set; } = "";

    public int ClaimantId { get; set; }

    public string ClaimantName { get; set; } = "";

    public string ClaimDetails { get; set; } = "";

    public string? ProofDetails { get; set; }

    // Indicates whether a private proof image is stored.
    public bool HasProofImage { get; set; }

    public string Status { get; set; } = "";

    public string? ReviewNote { get; set; }

    public string? ReviewerName { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public bool IsOwner { get; set; }
}


// =====================================================
// CLAIM REVIEW
// Used by administrators to approve or reject claims.
// =====================================================

public class LostFoundClaimReviewVm
{
    public int ClaimId { get; set; }

    [Required]
    public string Status { get; set; } = "Approved";

    [StringLength(600)]
    public string? ReviewNote { get; set; }
}


// =====================================================
// HANDOVER SCHEDULING
// =====================================================

public class LostFoundHandoverScheduleVm
{
    public int ClaimId { get; set; }

    [Required]
    public DateTime ScheduledAt { get; set; }

    [Required]
    [StringLength(200)]
    public string Location { get; set; } = "";

    [StringLength(600)]
    public string? Notes { get; set; }
}


// =====================================================
// HANDOVER DISPLAY
// =====================================================

public class LostFoundHandoverItemVm
{
    public int Id { get; set; }

    public int ReportId { get; set; }

    public int ClaimId { get; set; }

    public string ItemName { get; set; } = "";

    public string ReporterName { get; set; } = "";

    public string ClaimantName { get; set; } = "";

    public DateTime ScheduledAt { get; set; }

    public string Location { get; set; } = "";

    public string? Notes { get; set; }

    public string Status { get; set; } = "";

    public DateTime? ReporterConfirmedAt { get; set; }

    public DateTime? ClaimantConfirmedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public bool CanConfirm { get; set; }
}


// =====================================================
// ACTIVITY HISTORY DISPLAY
// =====================================================

public class LostFoundActivityItemVm
{
    public int Id { get; set; }

    public int ReportId { get; set; }

    public int? ClaimId { get; set; }

    public string ActorName { get; set; } = "";

    public string Action { get; set; } = "";

    public string? Details { get; set; }

    public DateTime CreatedAt { get; set; }
}


// =====================================================
// FOUND ITEM RECOVERY FORM
// Used when a user finds an item reported as lost.
// =====================================================

public class LostFoundRecoveryVm
{
    public int ReportId { get; set; }

    // Display-only information restored by the controller.
    public string ItemName { get; set; } = "";

    public string Category { get; set; } = "";

    public string Description { get; set; } = "";

    public string Location { get; set; } = "";

    public DateTime IncidentDate { get; set; }

    // Required proof photo for a found-item recovery report.
    [Required(ErrorMessage = "Please upload a photo.")]
    public IFormFile? ProofImage { get; set; }
}

// =====================================================
// MY CHATS
// Displays existing Lost & Found recovery conversations.
// =====================================================

public class LostFoundChatItemVm
{
    public int RecoveryId { get; set; }

    public int ReportId { get; set; }

    public string ItemName { get; set; } = "";

    public string Category { get; set; } = "";

    public string Location { get; set; } = "";

    public string RecoveryStatus { get; set; } = "";

    public DateTime CreatedAt { get; set; }

    public string OtherPartyName { get; set; } = "";

    public string CurrentUserRole { get; set; } = "";
}
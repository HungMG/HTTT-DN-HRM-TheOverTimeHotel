using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace OvertimeHotel.HRM.WebAdmin.Models;

public class AccountIndexViewModel
{
    public string? Keyword { get; set; }
    public int? RoleId { get; set; }
    public int? DepartmentId { get; set; }
    public bool? IsActive { get; set; }
    public DateOnly? AuditFrom { get; set; }
    public DateOnly? AuditTo { get; set; }
    public string? AuditDateValidationMessage { get; set; }
    public int TotalAccounts { get; set; }
    public int ActiveAccounts { get; set; }
    public int LockedAccounts { get; set; }
    public int AdminAccounts { get; set; }
    public int TotalFilteredAccounts { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 7;
    public int TotalPages { get; set; } = 1;
    public int TotalAuditLogs { get; set; }
    public int AuditPageNumber { get; set; } = 1;
    public int AuditPageSize { get; set; } = 5;
    public int TotalAuditPages { get; set; } = 1;
    public IReadOnlyList<AccountListItemViewModel> Accounts { get; set; } = [];
    public IReadOnlyList<SelectListItem> RoleOptions { get; set; } = [];
    public IReadOnlyList<SelectListItem> DepartmentOptions { get; set; } = [];
    public IReadOnlyList<AdminAuditLogViewModel> AuditLogs { get; set; } = [];
    public bool AuditLogAvailable { get; set; } = true;
}

public class AccountListItemViewModel
{
    public int AccountId { get; set; }
    public int EmployeeId { get; set; }
    public int? DepartmentId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public string? EmployeeStatus { get; set; }
}

public class AccountDetailViewModel
{
    public int AccountId { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateOnly? StartDate { get; set; }
    public string? EmployeeStatus { get; set; }
}

public class CreateAccountViewModel
{
    [Display(Name = "Nhân viên")]
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn nhân viên.")]
    public int EmployeeId { get; set; }

    [Display(Name = "Tên đăng nhập")]
    [Required(ErrorMessage = "Vui lòng nhập tên đăng nhập.")]
    [StringLength(50, MinimumLength = 3, ErrorMessage = "Tên đăng nhập phải có từ 3 đến 50 ký tự.")]
    [RegularExpression("^[a-zA-Z0-9._-]+$", ErrorMessage = "Tên đăng nhập chỉ được chứa chữ cái, số, dấu chấm, gạch dưới hoặc gạch ngang.")]
    public string Username { get; set; } = string.Empty;

    [Display(Name = "Vai trò")]
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn vai trò.")]
    public int RoleId { get; set; }

    [Display(Name = "Mật khẩu")]
    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Mật khẩu phải có ít nhất 8 ký tự.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Xác nhận mật khẩu")]
    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu.")]
    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Display(Name = "Kích hoạt ngay")]
    public bool IsActive { get; set; } = true;

    public IReadOnlyList<SelectListItem> EmployeeOptions { get; set; } = [];
    public IReadOnlyList<SelectListItem> RoleOptions { get; set; } = [];
}

public class EditAccountViewModel
{
    public int AccountId { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string EmployeeEmail { get; set; } = string.Empty;
    public bool IsActive { get; set; }

    [Display(Name = "Tên đăng nhập")]
    [Required(ErrorMessage = "Vui lòng nhập tên đăng nhập.")]
    [StringLength(50, MinimumLength = 3, ErrorMessage = "Tên đăng nhập phải có từ 3 đến 50 ký tự.")]
    [RegularExpression("^[a-zA-Z0-9._-]+$", ErrorMessage = "Tên đăng nhập chỉ được chứa chữ cái, số, dấu chấm, gạch dưới hoặc gạch ngang.")]
    public string Username { get; set; } = string.Empty;

    [Display(Name = "Vai trò")]
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn vai trò.")]
    public int RoleId { get; set; }

    [Display(Name = "Mật khẩu mới")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Mật khẩu mới phải có ít nhất 8 ký tự.")]
    [DataType(DataType.Password)]
    public string? NewPassword { get; set; }

    [Display(Name = "Xác nhận mật khẩu mới")]
    [DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    public string? ConfirmNewPassword { get; set; }

    [Display(Name = "Lý do thay đổi")]
    [StringLength(500, ErrorMessage = "Lý do thay đổi không được vượt quá 500 ký tự.")]
    public string? ChangeReason { get; set; }

    public IReadOnlyList<SelectListItem> RoleOptions { get; set; } = [];
    public IReadOnlyList<RolePermissionOptionViewModel> PermissionOptions { get; set; } = [];
}

public class RolePermissionOptionViewModel
{
    public int PermissionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool Granted { get; set; }
    public bool PartiallyGranted { get; set; }
}

public class AddRolePermissionsViewModel
{
    public int AccountId { get; set; }
    public List<int> PermissionIds { get; set; } = [];

    [Required(ErrorMessage = "Vui lòng nhập lý do cấp quyền.")]
    [StringLength(500, ErrorMessage = "Lý do không được vượt quá 500 ký tự.")]
    public string ChangeReason { get; set; } = string.Empty;
}

public class RolePermissionsViewModel
{
    public int RoleId { get; set; }
    public int AffectedAccountCount { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public bool IsManagerRole { get; set; }
    public List<int> PermissionIds { get; set; } = [];
    public bool ReportPermissionChanged { get; set; }
    [Required]
    [StringLength(500)]
    public string ChangeReason { get; set; } = string.Empty;
    public IReadOnlyList<SelectListItem> RoleOptions { get; set; } = [];
    public IReadOnlyList<RolePermissionOptionViewModel> PermissionOptions { get; set; } = [];
}

public class AdminAuditLogViewModel
{
    public long AuditLogId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string TargetUsername { get; set; } = string.Empty;
    public string ActionCode { get; set; } = string.Empty;
    public string ActionName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Reason { get; set; }
    public string? IpAddress { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public class UserProfileViewModel
{
    public int AccountId { get; set; }
    public int EmployeeId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public bool IsActive { get; set; }
    public ChangePasswordModel ChangePassword { get; set; } = new();
}

public class ChangePasswordModel
{
    [Required(ErrorMessage = "Vui lòng nhập mật khẩu hiện tại.")]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu hiện tại")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới.")]
    [StringLength(100, MinimumLength = 6, ErrorMessage = "Mật khẩu mới phải có ít nhất 6 ký tự.")]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu mới")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu mới.")]
    [DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "Mật khẩu xác nhận không khớp với mật khẩu mới.")]
    [Display(Name = "Xác nhận mật khẩu mới")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

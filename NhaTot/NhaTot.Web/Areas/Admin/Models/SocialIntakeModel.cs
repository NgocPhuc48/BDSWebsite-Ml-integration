using System.ComponentModel.DataAnnotations;

namespace NhaTot.Web.Areas.Admin.Models;

public sealed class SocialIntakeModel
{
    [StringLength(8000)]
    public string? Content { get; set; }

    [StringLength(8000)]
    public string? NoiDung { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập URL bài viết gốc trên mạng xã hội.")]
    [StringLength(1500)]
    public string OriginalUrl { get; set; } = "";

    public bool AllowContactShare { get; set; }

    [StringLength(150)]
    public string? CustomerName { get; set; }

    [StringLength(30)]
    public string? Phone { get; set; }

    [StringLength(20)]
    public string TransactionType { get; set; } = "BAN";
}

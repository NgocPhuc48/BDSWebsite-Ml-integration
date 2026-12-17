namespace NhaTot.Web.Services;

public static class WalletTransactionHelper
{
    public const string ConfigKeyAutoApproveVietQrDemo = "AUTO_APPROVE_VIETQR_DEMO";
    public const string TypePendingTopup = "CHO_DUYET_NAP";
    public const string TypeRejectedTopup = "TU_CHOI_NAP";
    public const string TypeUnlockBuyerSearch = "MO_TIM_NGUOI_MUA";

    public static string GetSignKind(string? loaiGiaoDich, decimal? rawSoDiem = null)
    {
        var code = (loaiGiaoDich ?? string.Empty).Trim().ToUpperInvariant();
        return code switch
        {
            TypePendingTopup => "PENDING",
            TypeRejectedTopup => "REJECTED",
            "NAP_TIEN_QR" or "NAP_DIEM" or "NAP_TIEN" or "TOPUP"
                or "HOAN_COC" or "HOAN_TIEN_COC" or "HOAN_COC_BAY_GIA" => "PLUS",
            "TRU_DIEM" or "TAM_GIU_COC" or "TRU_COC" or "TRU_COC_BAY_GIA" or "COC_BAY_GIA"
                or "NANG_CAP_PRO" or "GIA_HAN_PRO" or "MO_KHOA_KEO_MATCH" or TypeUnlockBuyerSearch => "MINUS",
            _ => (rawSoDiem ?? 0m) >= 0m ? "PLUS" : "MINUS"
        };
    }

    public static string GetLabel(string? loaiGiaoDich)
    {
        var code = (loaiGiaoDich ?? string.Empty).Trim().ToUpperInvariant();
        return code switch
        {
            "NAP_TIEN_QR" => "Nạp ví VietQR",
            "NAP_DIEM" => "Nạp điểm Admin",
            "NAP_TIEN" or "TOPUP" => "Nạp tiền vào ví",
            TypePendingTopup => "Chờ duyệt nạp VietQR",
            TypeRejectedTopup => "Từ chối lệnh nạp",
            "TAM_GIU_COC" or "TRU_COC" or "TRU_COC_BAY_GIA" or "COC_BAY_GIA" => "Tạm giữ cọc Bẫy giá",
            "TRU_DIEM" => "Trừ điểm tài khoản",
            "HOAN_COC" or "HOAN_TIEN_COC" or "HOAN_COC_BAY_GIA" => "Hoàn cọc Bẫy giá",
            "NANG_CAP_PRO" => "Nâng cấp Gói Pro",
            "GIA_HAN_PRO" => "Gia hạn Gói Pro",
            "MO_KHOA_KEO_MATCH" => "Mở khóa Kèo Match",
            TypeUnlockBuyerSearch => "Mở khóa Tìm người mua",
            _ => string.IsNullOrWhiteSpace(code) ? "Giao dịch ví" : code.Replace('_', ' ')
        };
    }
}

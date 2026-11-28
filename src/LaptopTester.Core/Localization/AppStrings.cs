using System.Collections.Concurrent;

namespace LaptopTester.Core.Localization;

/// <summary>Provides clear, centralized UI copy and diagnostic verdict text with English and Vietnamese support.</summary>
public sealed class LocalizationService
{
    private static readonly ConcurrentDictionary<string, string> EnglishTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["App.Subtitle"] = "Laptop hardware diagnostics & pre-purchase inspection",
        ["Nav.Dashboard"] = "Dashboard",
        ["Nav.QuickTest"] = "Quick Test",
        ["Nav.Hardware"] = "Hardware",
        ["Nav.Devices"] = "Devices",
        ["Nav.Report"] = "Report",
        ["Nav.History"] = "History",
        ["Nav.Settings"] = "Settings",

        ["Dashboard.Title"] = "System Overview",
        ["Dashboard.Subtitle"] = "Live hardware health, component specs, and quick pre-purchase check",
        ["Dashboard.Tile.Hardware"] = "Hardware Specs",
        ["Dashboard.Tile.Battery"] = "Battery Health",
        ["Dashboard.Tile.AntiFake"] = "Genuine Audit",
        ["Dashboard.Tile.Benchmark"] = "Benchmark",
        ["Dashboard.SystemInfo"] = "System Information",
        ["Dashboard.Rescan"] = "Refresh Specs",
        ["Dashboard.CopySpecs"] = "Copy Specs",
        ["Dashboard.StartQuickCheck"] = "Start Quick Check (3 min)",
        ["Dashboard.AboutTitle"] = "LaptopTester Open Edition",
        ["Dashboard.AboutDesc"] = "All-in-one laptop inspection tool. Verifies genuine hardware specs across Windows and BIOS, measures real battery wear, checks screen pixels, keyboard, audio, USB ports, and exports shareable reports.",
        ["Dashboard.Tip"] = "Press F2 to walk through 10 essential checks and get an overall health score out of 100.",

        ["AntiFake.Title"] = "Genuine Part Audit",
        ["AntiFake.Subtitle"] = "Compares Windows specs, Registry, and BIOS firmware to detect edited parts or relabeled drives",
        ["AntiFake.ScanBtn"] = "Run Genuine Spec Check",
        ["AntiFake.Clean"] = "Verified — All hardware specs match across Windows and firmware",
        ["AntiFake.Warning"] = "Warning — Mismatched or suspicious hardware details found",
        ["AntiFake.SourceHeader"] = "Windows vs. BIOS Firmware",
        ["AntiFake.SourceSub"] = "Genuine parts report the same identity in Windows, Registry, and BIOS firmware.",

        ["Battery.Title"] = "Battery Health & Drain Test",
        ["Battery.Subtitle"] = "Checks factory design capacity vs. current max charge, battery wear, charge cycles, and real drain under load",
        ["Battery.ScanBtn"] = "Check Battery",
        ["Battery.StressStart"] = "Start 30s Drain Test",
        ["Battery.StressStop"] = "Stop Drain Test",

        ["QuickTest.Title"] = "Quick Test Wizard (10 Steps)",
        ["QuickTest.Subtitle"] = "Guided inspection of core hardware, storage, battery, audio, screen, and input devices",
        ["QuickTest.RunAuto"] = "Run Auto Checks",
        ["QuickTest.Pass"] = "Pass",
        ["QuickTest.Fail"] = "Fail",
        ["QuickTest.Skip"] = "Skip",

        ["Verdict.Good"] = "Good — Everything looks healthy",
        ["Verdict.Consider"] = "Use Caution — Review flagged items",
        ["Verdict.DoNotBuy"] = "Not Recommended — Serious issues found",
        ["Verdict.NotTested"] = "Not Tested Yet",

        ["Report.Title"] = "Diagnostic Report",
        ["Report.ExportHtml"] = "Export Report (PDF / HTML)",
        ["Report.ExportJson"] = "Export JSON",
        ["Report.SaveSession"] = "Save to History",

        ["History.Title"] = "Test History",
        ["History.Refresh"] = "Refresh",
        ["History.Clear"] = "Clear All",

        ["Settings.Title"] = "Settings",
        ["Settings.Privilege"] = "App Permissions (Administrator Mode)"
    };

    private static readonly ConcurrentDictionary<string, string> VietnameseTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["App.Subtitle"] = "Kiểm tra phần cứng & đánh giá laptop trước khi mua",
        ["Nav.Dashboard"] = "Tổng quan",
        ["Nav.QuickTest"] = "Kiểm tra nhanh",
        ["Nav.Hardware"] = "Phần cứng",
        ["Nav.Devices"] = "Thiết bị",
        ["Nav.Report"] = "Báo cáo",
        ["Nav.History"] = "Lịch sử",
        ["Nav.Settings"] = "Cài đặt",

        ["Dashboard.Title"] = "Tổng quan hệ thống",
        ["Dashboard.Subtitle"] = "Tình trạng phần cứng trực tiếp, thông số linh kiện và kiểm tra nhanh",
        ["Dashboard.Tile.Hardware"] = "Thông số phần cứng",
        ["Dashboard.Tile.Battery"] = "Sức khỏe pin",
        ["Dashboard.Tile.AntiFake"] = "Kiểm tra chính hãng",
        ["Dashboard.Tile.Benchmark"] = "Hiệu năng",
        ["Dashboard.SystemInfo"] = "Thông tin hệ thống",
        ["Dashboard.Rescan"] = "Quét lại",
        ["Dashboard.CopySpecs"] = "Sao chép cấu hình",
        ["Dashboard.StartQuickCheck"] = "Bắt đầu kiểm tra nhanh (3 phút)",
        ["Dashboard.AboutTitle"] = "LaptopTester Open Edition",
        ["Dashboard.AboutDesc"] = "Công cụ kiểm tra laptop toàn diện: đối chiếu phần cứng Windows và BIOS, đo độ chai pin, kiểm tra màn hình, bàn phím, âm thanh, cổng USB và xuất báo cáo.",
        ["Dashboard.Tip"] = "Nhấn F2 để chạy 10 bước kiểm tra cốt lõi và nhận điểm sức khỏe tổng thể trên 100.",

        ["AntiFake.Title"] = "Kiểm tra linh kiện chính hãng",
        ["AntiFake.Subtitle"] = "So sánh thông số Windows, Registry và BIOS để phát hiện linh kiện bị sửa thông số",
        ["AntiFake.ScanBtn"] = "Kiểm tra phần cứng",
        ["AntiFake.Clean"] = "Đã xác minh — Toàn bộ thông số khớp giữa Windows và BIOS",
        ["AntiFake.Warning"] = "Cảnh báo — Phát hiện thông số không khớp hoặc bất thường",
        ["AntiFake.SourceHeader"] = "So sánh Windows và BIOS",
        ["AntiFake.SourceSub"] = "Linh kiện thật cho cùng thông số trên Windows, Registry và BIOS.",

        ["Battery.Title"] = "Sức khỏe pin & kiểm tra xả",
        ["Battery.Subtitle"] = "So sánh dung lượng thiết kế và thực tế, chu kỳ sạc và độ sụt pin dưới tải",
        ["Battery.ScanBtn"] = "Kiểm tra pin",
        ["Battery.StressStart"] = "Chạy xả pin 30s",
        ["Battery.StressStop"] = "Dừng xả pin",

        ["QuickTest.Title"] = "Kiểm tra nhanh (10 bước)",
        ["QuickTest.Subtitle"] = "Kiểm tra lần lượt phần cứng, ổ cứng, pin, âm thanh, màn hình và thiết bị nhập",
        ["QuickTest.RunAuto"] = "Chạy kiểm tra tự động",
        ["QuickTest.Pass"] = "Đạt",
        ["QuickTest.Fail"] = "Lỗi",
        ["QuickTest.Skip"] = "Bỏ qua",

        ["Verdict.Good"] = "Tốt — Máy hoạt động ổn định",
        ["Verdict.Consider"] = "Cần lưu ý — Kiểm tra lại các mục cảnh báo",
        ["Verdict.DoNotBuy"] = "Không nên mua — Phát hiện lỗi nghiêm trọng",
        ["Verdict.NotTested"] = "Chưa kiểm tra",

        ["Report.Title"] = "Báo cáo kiểm tra",
        ["Report.ExportHtml"] = "Xuất báo cáo (PDF / HTML)",
        ["Report.ExportJson"] = "Xuất JSON",
        ["Report.SaveSession"] = "Lưu vào lịch sử",

        ["History.Title"] = "Lịch sử kiểm tra",
        ["History.Refresh"] = "Làm mới",
        ["History.Clear"] = "Xóa tất cả",

        ["Settings.Title"] = "Cài đặt",
        ["Settings.Privilege"] = "Quyền ứng dụng (Quản trị viên)"
    };

    public string CurrentLanguage { get; private set; } = "en";

    public event Action? LanguageChanged;

    public void SetLanguage(string? languageCode)
    {
        string normalized = NormalizeLanguage(languageCode);
        if (string.Equals(CurrentLanguage, normalized, StringComparison.OrdinalIgnoreCase))
            return;
        CurrentLanguage = normalized;
        LanguageChanged?.Invoke();
    }

    public static string NormalizeLanguage(string? languageCode) =>
        languageCode?.Trim().ToLowerInvariant() switch
        {
            "vi" or "vi-vn" or "vietnamese" => "vi",
            _ => "en"
        };

    public string Get(string key)
    {
        if (CurrentLanguage == "vi" && VietnameseTable.TryGetValue(key, out string? viVal))
            return viVal;
        return EnglishTable.TryGetValue(key, out string? enVal) ? enVal : key;
    }

    internal static IReadOnlyCollection<string> AllKeys => EnglishTable.Keys.ToArray();
}

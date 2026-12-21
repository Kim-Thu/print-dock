# ADR 0002: UI framework cross-platform — Avalonia

- **Trạng thái:** Proposed (thành Accepted khi PR này được merge)
- **Ngày:** 2026-12-22
- **Issue:** #18
- **Liên quan:** ADR 0001 (kiến trúc cross-platform), #11 (Desktop UI, Phase 3),
  #2 (bootstrap solution), #23 (CI matrix)

## Bối cảnh

PrintDock cần một desktop shell chạy trên cả Windows và Linux, hiển thị
diagnostic session thật (Simple + Technical view), trạng thái
Unsupported/Unavailable/Failed phân biệt rõ, repair plan trước khi mutation,
và export report. UI không được gọi shell/OS API trực tiếp và không được chứa
business logic.

Quyết định framework phải có trước #11, nhưng việc dựng UI chỉ bắt đầu ở
Phase 3 khi pipeline chẩn đoán thật đã tồn tại — không UI giả, không mock
data trong production wiring.

## Quyết định

**Dùng Avalonia UI trên .NET 10 LTS, kiến trúc MVVM, cho desktop shell duy
nhất của PrintDock trên Windows và Linux.**

- View/ViewModel nằm trong project UI riêng (tạo ở #11), chỉ phụ thuộc
  `PrintDock.Application` và contracts của Core. Core/Application không biết
  Avalonia tồn tại; thay shell sau này không chạm vào diagnostic/repair logic.
- Compiled bindings + ViewModel test được không cần dựng cửa sổ; thư viện
  MVVM cụ thể (vd CommunityToolkit.Mvvm) chốt ở #11 theo nhu cầu thật, không
  khóa ở ADR này.
- Version Avalonia được pin tại thời điểm bootstrap UI (#11) sau khi kiểm
  chứng tương thích .NET 10 LTS và support tier của Windows/Linux đích;
  nâng version là thay đổi có chủ đích, qua PR riêng kèm test. Tại thời điểm
  viết ADR, tài liệu Avalonia cho biết desktop (Windows/macOS/Linux) yêu cầu
  tối thiểu .NET 8 và bản hiện hành hỗ trợ .NET 10 (xem Tham khảo) — nhưng
  PrintDock target .NET 10 LTS vì .NET 8 đã hết hỗ trợ ngày 2026-11-10.
- Nâng quyền không phải việc của UI framework: UI chỉ gửi yêu cầu qua
  Application; cơ chế UAC (Windows) / polkit-sudo (Linux) nằm ở adapter/host
  theo ADR 0001.

## Đánh giá theo tiêu chí của #18

| Tiêu chí | Avalonia | Ghi chú |
|---|---|---|
| Windows + Linux | Đạt: một codebase XAML/C#, backend Win32 trên Windows, X11 (Wayland opt-in ở bản mới) trên Linux | Support tier theo từng bản OS/distro phải kiểm chứng lại khi pin version ở #11 |
| Native dialogs / desktop integration | Đạt: file/folder picker qua StorageProvider, window/clipboard/tray theo platform API của Avalonia | Không tự vẽ dialog giả; dùng cơ chế native mà framework cung cấp |
| Accessibility | Đạt có điều kiện: automation peer theo API accessibility của từng OS (UI Automation trên Windows, AT-SPI trên Linux), keyboard navigation | Phải kiểm chứng thực tế bằng screen reader + keyboard-only ở #11 trên cả hai OS; không coi tài liệu là bằng chứng |
| Packaging | Đạt: `dotnet publish` framework-dependent hoặc self-contained; MSIX/installer Windows và deb/rpm/AppImage Linux là quyết định Phase 6 | Không khóa vào Store/MSIX; signing/checksum thuộc Phase 6 |
| Startup / footprint | Chưa đo — không khẳng định số liệu khi chưa có app | Đo ở #11 trên máy đích thật; đặt budget startup/memory trong issue đó và coi là exit criteria, không tối ưu cảm tính |
| Bảo trì dài hạn | Đạt: mã nguồn mở MIT, phát triển tích cực, hệ sinh thái control/MVVM trưởng thành | Rủi ro version churn giảm bằng pin version + nâng cấp qua PR riêng |
| Theming | Đạt: styling/selector, theme sáng/tối theo hệ thống, control template tùy biến | Simple view và Technical view dùng cùng design system |
| Elevation an toàn | Trung tính (đúng thiết kế): framework không quyết định elevation; adapter/host xử lý theo từng action | UI không chạy shell, không tự nâng quyền cả app |
| CI / testability | Đạt: build trên Windows + Linux runner; headless platform cho UI test; ViewModel test thuần | Lane CI thuộc #23; UI test không cần máy in thật |

## Phương án đã loại

- **WPF:** chỉ chạy Windows. Dùng WPF cho shell chính đồng nghĩa bỏ Linux
  hoặc duy trì hai UI. Loại.
- **WinUI 3 / Windows App SDK:** chỉ chạy Windows, thêm ràng buộc
  packaging/runtime của Windows. Loại cùng lý do.
- **.NET MAUI:** không có desktop Linux native trong ma trận hỗ trợ chính
  thức; thế mạnh là mobile/Windows/macOS. Không đáp ứng yêu cầu Linux
  first-class. Loại.
- **Web-based desktop shell (Electron/Tauri):** kéo theo runtime webview +
  stack JS/TS (Electron) hoặc Rust (Tauri) song song với .NET core; bề mặt
  tấn công và chi phí IPC cho elevation/repair lớn hơn, footprint Electron
  cao, trong khi nhu cầu UI của PrintDock là form/list/report — không cần
  web platform. Chỉ xét lại nếu có yêu cầu mà Avalonia chứng minh được là
  không đáp ứng. Loại ở hiện tại.
- **Hai UI native riêng (WPF + GTK):** nhân đôi chi phí UI/test/design cho
  một MVP; logic dùng chung vẫn phải tách như ADR 0001 nên không tiết kiệm
  được phần khó. Loại.

## Hệ quả

Tích cực:

- Một shell, một design system, một bộ ViewModel test cho cả hai OS.
- XAML/MVVM quen thuộc với .NET desktop; compiled bindings bắt lỗi binding
  lúc build.
- Core/Application độc lập UI framework: nếu Avalonia không còn phù hợp,
  thay shell là việc của tầng UI, không phải viết lại sản phẩm.

Đánh đổi / rủi ro:

- Avalonia tự vẽ control (Skia) thay vì dùng native control của OS: diện mạo
  nhất quán nhưng khác biệt nhỏ về hành vi native có thể xuất hiện, đặc biệt
  trên Linux với nhiều desktop environment (X11/Wayland). Giảm thiểu: kiểm
  chứng trên distro đích ở #11/#15, ghi support matrix rõ ở Phase 6.
- Accessibility trên Linux phụ thuộc AT-SPI và desktop environment; coi là
  hạng mục kiểm chứng bắt buộc, không giả định đạt.
- Startup/footprint chưa có số đo; budget và phép đo là điều kiện của #11,
  và kết quả đo xấu bất thường là lý do mở lại ADR này bằng ADR mới.

## Đối chiếu acceptance criteria của #18

- [x] UI framework hỗ trợ cả Windows và Linux — Avalonia, bảng đánh giá trên.
- [x] Core/Application độc lập UI framework — bất biến trong Quyết định và
  ADR 0001 mục 2.
- [x] Hệ quả packaging đã ghi — hàng Packaging; quyết định installer cụ thể
  thuộc Phase 6.
- [x] Quyết định ghi lại trước khi implement #11 — ADR này; UI chỉ bắt đầu ở
  Phase 3.

## Việc tiếp theo sau ADR này

1. #2 bootstrap solution **không** tạo project UI (Phase 0 không UI); chỉ bảo
   đảm target framework .NET 10 LTS tương thích quyết định này.
2. #11 pin version Avalonia, đo startup/memory, kiểm chứng accessibility và
   native dialogs trên Windows + Linux đích trước khi coi UI là đạt.
3. Phase 6 chốt packaging/signing/support matrix.

## Tham khảo

- Avalonia, Supported platforms (Windows/Linux, yêu cầu .NET cho desktop):
  https://docs.avaloniaui.net/docs/supported-platforms
- Microsoft, .NET support policy (.NET 8 hết hỗ trợ 2026-11-10; .NET 10 LTS
  tới 2028-11-14):
  https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- `docs/ARCHITECTURE.md` mục "UI framework", `docs/ROADMAP.md` Phase 3.

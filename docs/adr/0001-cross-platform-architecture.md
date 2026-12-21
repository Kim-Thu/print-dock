# ADR 0001: Kiến trúc cross-platform với capability adapters

- **Trạng thái:** Proposed (thành Accepted khi PR này được merge)
- **Ngày:** 2026-12-22
- **Issue:** #17
- **Liên quan:** ADR 0002 (UI framework), #2 (bootstrap solution), #3 (contracts),
  #23 (CI matrix Windows + Linux)

## Bối cảnh

PrintDock chẩn đoán và sửa lỗi máy in LAN trên cả Windows và Linux ngay từ
MVP. Backlog ban đầu thiên về Windows (Print Spooler, Registry, WPF/WinUI).
Nếu dựng solution theo hướng đó trước, Linux sẽ thành bản port muộn và
Core/Application bị khóa vào API Windows.

Hai hệ điều hành khác nhau ở cơ chế in (Spooler/SMB/RPC so với CUPS/IPP/Samba)
nhưng giống nhau ở quy trình chẩn đoán:

```text
Collect -> Diagnose -> Explain -> Plan -> Repair -> Verify -> Report
```

Quyết định này phải chốt trước khi bootstrap solution (#2), vì project layout
và chiều phụ thuộc là thứ khó đổi nhất sau khi đã có code.

## Quyết định

### 1. Layer và project layout

```text
src/
  PrintDock.Core/               domain, capability contracts, result/evidence model
  PrintDock.Diagnostics/        probe orchestration, hypothesis engine (dùng contracts)
  PrintDock.Repairs/            repair planning/verification (dùng contracts)
  PrintDock.Application/        use-case orchestration, session, report
  PrintDock.Platform.Windows/   adapter Windows: Spooler, SMB/RPC, elevation UAC
  PrintDock.Platform.Linux/     adapter Linux: CUPS, IPP/IPPS, Samba, polkit/sudo
  (PrintDock.App / UI: Phase 3, issue #11, theo ADR 0002)
tests/
  PrintDock.Core.Tests/
  PrintDock.Diagnostics.Tests/
  PrintDock.Repairs.Tests/
  PrintDock.Application.Tests/
  PrintDock.Platform.Windows.Tests/
  PrintDock.Platform.Linux.Tests/
```

- Không tạo project `PrintDock.Platform` dùng chung ở Phase 0. Capability
  contracts nằm trong `PrintDock.Core`; một project "Platform" trống chỉ tạo
  thêm biên mơ hồ. Chỉ tách khi có code dùng chung thật giữa hai adapter và
  code đó không thuộc Core.
- Không tạo project UI/App ở Phase 0. UI chỉ bắt đầu ở Phase 3 (#11) khi đã
  có pipeline chẩn đoán thật, để tránh UI giả. ADR 0002 chốt framework trước,
  không có nghĩa là dựng shell trước.
- Target framework: **.NET 10 LTS** cho mọi project dùng chung. .NET 8 đã hết
  hỗ trợ ngày 2026-11-10; .NET 10 LTS được hỗ trợ tới 2028-11-14 (xem Tham
  khảo). Adapter Windows chỉ dùng `net10.0-windows` khi thật sự cần API
  Windows-only; mặc định vẫn là `net10.0` để compile được ở mọi lane CI mà
  điều kiện cho phép.

### 2. Chiều phụ thuộc (không có ngoại lệ ngầm)

```text
Core            -> (không phụ thuộc project nào)
Diagnostics     -> Core
Repairs         -> Core
Application     -> Core, Diagnostics, Repairs
Platform.*      -> Core
UI/App (Phase 3)-> Application (+ adapter, chỉ ở composition root)
```

- Core/Application/Diagnostics/Repairs **không** tham chiếu WPF, WinUI,
  Win32, CUPS, shell tool hay bất kỳ API OS-specific nào. Đây là điều kiện
  CI kiểm chứng được (#23), không chỉ là quy ước trên giấy.
- Adapter implement contracts của Core; Core không biết adapter tồn tại.
  Không circular dependency.
- Chỉ composition root (host của app, Phase 3) mới được biết adapter cụ thể
  của OS đang chạy và đăng ký nó vào DI. UI và Application chỉ thấy
  contracts. Hình thức host/packaging cụ thể chốt ở #11, nhưng không được
  phá bất biến này.
- Trong Phase 0–2, test dùng fake adapter; việc "chọn adapter lúc runtime"
  được kiểm chứng bằng test đăng ký DI với fake, chưa cần app thật.

### 3. Capability contracts

- Trừu tượng hóa chỉ ở biên thật: print service, printer inventory,
  connection/share, environment, elevation/repair execution. Không tạo
  interface cho mọi class.
- Contract mô tả **khả năng** (capability), không mô tả cơ chế OS. Ví dụ
  "trạng thái dịch vụ in" là một capability: Windows map sang Print Spooler,
  Linux map sang CUPS scheduler. Tên contract không chứa "Spooler" hay
  "CUPS".
- Cùng một contract chỉ dùng chung khi ngữ nghĩa thật sự khớp. Khác ngữ nghĩa
  thì tách contract hoặc trả `Unsupported`, không ép hai OS vào một abstraction
  sai.
- Mọi contract là async, nhận `CancellationToken`, có timeout ở tầng gọi, và
  trả structured result kèm evidence — không throw exception cho lỗi vận hành
  dự kiến được (mất mạng, access denied, service stopped...).

### 4. Unsupported ≠ Failed ≠ Unknown

Trạng thái kết quả phải phân biệt rõ (chi tiết enum thuộc #3, ADR này chốt
ngữ nghĩa):

| Trạng thái | Ngữ nghĩa |
|---|---|
| `Pass` / `Fail` | Đã kiểm tra và có kết luận đạt / không đạt |
| `Warning` | Có bất thường nhưng chưa kết luận là nguyên nhân |
| `Unsupported` | Capability không áp dụng được cho platform/protocol này (theo thiết kế) |
| `Unavailable` | Capability có hỗ trợ nhưng thành phần phụ thuộc đang thiếu (vd: CUPS chưa cài) |
| `Unknown` | Không xác định được (thiếu quyền đọc, timeout, dữ liệu mâu thuẫn) |
| `Skipped` | Không chạy vì precondition không thỏa |

`Unsupported` và `Unavailable` không bao giờ được báo cáo thành lỗi của người
dùng hay của máy in, và không được kích hoạt repair. Một probe fail/timeout
không làm crash cả diagnostic session; evidence đã thu vẫn được giữ.

### 5. Protocol model độc lập với OS

- SMB, IPP, IPPS, local queue/USB là **protocol**, không phải định danh hệ
  điều hành. Linux client kết nối máy in share từ Windows qua Samba/SMB;
  Windows client kết nối máy in IPP. Model không được suy ra OS từ protocol
  hay ngược lại.
- `PrinterTarget` là typed value đã validate/normalize (#4): protocol, host,
  port, share/queue name. UNC/URI được dựng từ typed values, không nối chuỗi
  từ user input.
- Credential không nằm trong target model, không nằm trong URI được log.
  Khi cần xác thực, chỉ giữ credential reference; giá trị thật không vào
  log/report (redaction ở biên logging, #10).

### 6. Bảo mật và hiệu năng ở biên adapter

- Adapter là nơi duy nhất được gọi OS API / process. Ưu tiên typed/structured
  API; process invocation là lựa chọn cuối, với executable cố định và
  argument tách riêng — không bao giờ `bash -c` / nối user input vào command
  string, không parse localized CLI output khi có API có cấu trúc.
- App không chạy Administrator/root mặc định. Chẩn đoán read-only chạy
  non-admin/non-root; nâng quyền theo từng repair action (UAC trên Windows,
  polkit/sudo trên Linux) qua contract, không phải do UI tự gọi shell.
- Mọi mutation (Phase 4) đi qua repair plan: precondition + xác nhận +
  snapshot/rollback khi khả thi + verify riêng sau sửa. ADR này không cho
  phép bất kỳ mutation nào ở Phase 0–3.
- Probe có timeout + cancellation, giới hạn concurrency, giới hạn kích thước
  output của process; không block UI thread; không retry vô hạn. Tối ưu theo
  số đo của từng phase, không tối ưu cảm tính.

## Hệ quả

Tích cực:

- Windows và Linux là first-class ngay từ foundation; thêm platform sau này
  là thêm adapter, không viết lại Core.
- Hypothesis engine (#9) và UI (#11) test được bằng fixtures/fake adapter,
  không cần máy in thật.
- CI (#23) fail được khi shared code vô tình thành Windows-only.

Đánh đổi / rủi ro:

- Nhiều project hơn một app Windows đơn lẻ; chi phí này trả một lần ở #2.
- Capability contract thiết kế sai sẽ lộ ra khi adapter thứ hai implement.
  Giảm thiểu: Phase 2A và 2B chạy song song trên cùng contracts, sửa contract
  khi bằng chứng cho thấy ngữ nghĩa không khớp — trước khi UI phụ thuộc vào
  chúng.
- Một số tính năng chỉ có trên một OS sẽ mãi là `Unsupported` trên OS còn
  lại. Đó là kết quả đúng, không phải thiếu sót cần che giấu.

## Phương án đã loại

- **Windows-first, port Linux sau:** khóa Core vào Spooler/Registry/WPF;
  chi phí port lại lớn hơn chi phí adapter ngay từ đầu. Loại.
- **Một project chung, `#if WINDOWS` rải khắp nơi:** biên OS không kiểm chứng
  được bằng CI, dễ rò API Windows vào shared code. Loại.
- **Plugin adapter nạp động từ assembly ngoài:** thêm bề mặt tấn công (nạp
  code tùy ý) và độ phức tạp versioning mà MVP không cần. Loại; adapter được
  chọn ở composition root lúc build/host.

## Đối chiếu acceptance criteria của #17

- [x] Core/Application build trên Windows và Linux — quyết định mục 1–2,
  kiểm chứng thực tế ở #2 + #23.
- [x] Không Windows-only API trong Core/Application — bất biến mục 2, CI
  #23 là cơ chế cưỡng chế.
- [x] Adapter chọn được lúc runtime — composition root mục 2; Phase 0 kiểm
  chứng bằng fake adapter.
- [x] Unsupported capability hiển thị sạch — ngữ nghĩa mục 4; UI hiển thị ở
  #11.
- [x] Hai adapter implement cùng high-level contracts khi ngữ nghĩa khớp —
  mục 3.
- [x] Protocol (SMB, IPP/IPPS) không hardcode thành OS identity — mục 5.

## Việc tiếp theo sau ADR này

1. Sửa body Epic #1 và #2 cho khớp roadmap cross-platform (đề xuất kèm trong
   PR này; thực hiện trên GitHub sau khi ADR merge).
2. Bootstrap solution theo layout mục 1 (#2 đã sửa) cùng CI matrix (#23) —
   một branch/PR riêng.
3. Contracts chi tiết (#3) hiện thực hóa ngữ nghĩa mục 3–5.

## Tham khảo

- Microsoft, .NET support policy (LTS 3 năm; .NET 8 hết hỗ trợ 2026-11-10,
  .NET 10 LTS tới 2028-11-14):
  https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- `docs/ARCHITECTURE.md`, `docs/ROADMAP.md` trong repo này.

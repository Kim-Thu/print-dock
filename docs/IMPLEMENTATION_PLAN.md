# Implementation Plan

Tài liệu này nối backlog với thứ tự xây dựng. Mục tiêu là tránh bắt đầu từ UI
hoặc các registry workaround trước khi có diagnostic core. Quyết định nền:
ADR 0001 (kiến trúc cross-platform, #17), ADR 0002 (Avalonia, #18).

Nguyên tắc xuyên suốt: phase tách rõ, không vẽ thêm tính năng ngoài
blueprint/issue hiện có; diagnose-before-repair; không UI giả; bảo mật,
SOLID/mở rộng, tối ưu và hiệu năng theo số đo từng phase.

## Dependency graph

```text
#17 (ADR 0001) ─┬─> #2 (solution) ─┬─> #3 (contracts) ─┬─> #4 ─> #6 ─┐
#18 (ADR 0002) ─┘        │         │                    │         │
                         ├─> #23 (CI matrix)            ├─> #5,#7,#8 (2A)
                         ├─> #15 (QA fixtures)          ├─> #19,#20,#21 (2B)
                         └─> #10 (logging)              └─> #9 (hypothesis)
#3 + #9 + #10 ─> #11 (UI Avalonia, Phase 3)
#3 + #9 + #12 ─> #13, #14 (repair Windows)
#3 + #9 + #12 ─> #22 (repair Linux)
#9 + evidence thật ─> #16 (research; implementation là issue mới khi đủ evidence)
```

## Phase 0 — Cross-platform Foundation

#17, #18 (ADR, xong ở PR #24), #2, #3, #10, #15, #23.

Exit: fresh clone restore/build/test trên Windows + Linux; Core/Application
không tham chiếu WPF/WinUI/Win32/CUPS/shell; contracts serialize JSON được,
Unsupported phân biệt Failed; logging có correlation id + redaction test;
CI fail nếu shared code thành Windows-only; QA matrix có failure-scenario
fixtures. Không UI, không action thay đổi hệ thống ở phase này.

## Phase 1 — Shared Read-only Diagnostics

#4, #6, #9. Input invalid bị chặn trước OS adapter; probe độc lập có
timeout/cancellation; hypothesis engine có supporting/contradicting evidence,
Unknown là kết quả hợp lệ. Một diagnostic session chạy thật không cần
Administrator/root.

## Phase 2A — Windows Adapter

#5, #7, #8. Chạy non-admin; field không đọc được là UNKNOWN/warning, không
crash session; phân biệt share-not-found / access-denied / network path / RPC;
diagnostic không tự tạo connection.

## Phase 2B — Linux Adapter

#19, #20, #21. Read-only không cần root; thiếu CUPS/Samba là
Unsupported/Unavailable, không crash; không giả định mọi distro có systemd;
credential trong URI không bao giờ vào log; IPP/SMB là protocol, không phải
định danh OS.

## Phase 3 — Desktop UI

#11. UI Avalonia hiển thị dữ liệu chẩn đoán thật (Simple + Technical), không
mock/fake session trong production wiring; async, có cancel; user thấy repair
plan trước mutation; UI không gọi OS API/shell trực tiếp.

## Phase 4A/4B — Safe Repairs

#12, #13, #14 (Windows), #22 (Linux). Mọi mutation: precondition + plan +
confirmation + quyền tối thiểu theo action + before/after log + verify riêng
sau sửa. Exact-target only; kết quả PARTIAL khi sửa thành công một nửa; MVP
chỉ mutation rủi ro thấp, không chạm registry.

## Phase 5 — Error-specific

#16 nghiên cứu 0x0000011b / 0x00000709 theo evidence. Không copy registry
tweak từ Internet để auto-apply; workaround hạ security posture không mặc
định. Chỉ mở implementation issue khi evidence + compatibility/test plan đủ rõ.

## Phase 6 — Hardening & Release

Chưa có issue; tạo khi tới phase: test matrix hai OS, packaging Windows +
Linux, security review, dependency audit, checksum/signing khi khả thi,
support matrix công bố rõ.

## Test lanes

- Unit/shared tests chạy trên cả Windows và Linux trong CI thường; không test
  nào cần máy in thật.
- Platform integration tests gắn trait `Category=Integration`, chỉ chạy khi
  maintainer dispatch workflow thủ công.
- Destructive tests chỉ explicit opt-in trong disposable environment.

## Pull request rule

Một task = một branch = một PR, không push thẳng `master`. PR nên: link issue;
nêu diagnostic/repair IDs thêm vào (nếu có); mô tả side effects; kèm tests;
cập nhật docs nếu behavior đổi; không âm thầm mở rộng privilege hay registry
scope. PR chỉ merge khi CI xanh và acceptance criteria của issue đạt.

# QA Matrix

Version: 1 (2026-12-23). Ma trận kiểm thử của PrintDock, cập nhật theo từng
phase; thay đổi matrix là thay đổi có review trong PR, không sửa ngầm.

## Nguyên tắc

- CI unit tests không cần máy in thật; shared fixtures chạy trên cả Windows
  và Linux (`tests/PrintDock.Core.Tests/Fixtures`).
- Platform integration tests gắn trait `Category=Integration`, chỉ chạy khi
  maintainer dispatch workflow thủ công.
- Destructive tests (restart service, xoá connection/queue) chỉ explicit
  opt-in trong disposable environment, không bao giờ chạy trong CI thường.
- Fixture không chứa credential thật; evidence trong fixture là dữ liệu an
  toàn để log/export.

## Client matrix

| Client | Phiên bản | Kiến trúc | Lane |
|---|---|---|---|
| Windows | 10 22H2, 11 (build được hỗ trợ) | x64; ARM64 khi có môi trường | CI `windows-latest` + máy thật Phase 2A/6 |
| Linux | Ubuntu LTS hiện hành, Debian stable, Fedora hiện hành | x64; ARM64 khi có môi trường | CI `ubuntu-latest` + máy thật Phase 2B/6 |

Distro/build cụ thể được chốt lại ở Phase 6 support matrix; bảng này không
hứa hỗ trợ ngoài các lane đã kiểm chứng.

## Server / target matrix

| Target | Ghi chú |
|---|---|
| Windows 10/11 share host (SMB) | Scenario chính của MVP |
| Windows Server share host | Chỉ thêm khi có môi trường test thật |
| Linux CUPS server (IPP/IPPS) | Phase 2B |
| Samba share trên Linux | Phase 2B, protocol SMB không đồng nghĩa OS |
| Máy in IPP/IPPS trực tiếp | Phase 2B |

## Network scenarios

| Scenario | Fixture | Kỳ vọng |
|---|---|---|
| Hostname resolve fail | `hostname-resolution-fail` | Probe phụ thuộc bị Skipped, không crash session |
| ICMP blocked, TCP/445 open | `icmp-blocked-tcp445-open` | Không báo server offline (evidence mâu thuẫn) |
| TCP/445 blocked | `tcp445-blocked` | Phân loại lỗi mạng, không đổ cho printer |
| Server offline | `server-offline` | Mọi probe fail có cấu trúc, session vẫn hoàn thành |
| IP works, hostname fail | (Phase 1, #4/#6) | Gợi ý dùng IP, ghi rõ evidence |

## Printing scenarios

| Scenario | Fixture | Kỳ vọng |
|---|---|---|
| Spooler stopped | `spooler-stopped` | Inventory Unknown, không crash |
| Share missing | `share-missing` | Phân biệt share-not-found với network failure |
| Permission denied | `permission-denied` | Phân biệt access-denied, không tự sửa quyền |
| Stale connection | `stale-connection` | Cảnh báo exact target, không xoá connection khác |
| Driver/queue error | `driver-queue-error` | Queue state có cấu trúc, native code giữ nguyên |
| CUPS unavailable | `cups-unavailable` | Unavailable/Unsupported, không báo Fail |
| CUPS queue disabled | `cups-queue-disabled` | Phân biệt queue disabled với CUPS missing |
| IPP auth failed | `ipp-auth-failed` | Auth failure phân biệt network failure |
| Already connected, healthy | (Phase 2A, #8) | Không repair khi không có lỗi |

## Fixtures

`tests/PrintDock.Core.Tests/Fixtures/*.json` là `DiagnosticSession` đã
serialize theo `PrintDockJson` (camelCase, enum dạng string), gồm native
error mappings và evidence mâu thuẫn. Fixture mới phải qua test load +
invariant trong `FixtureTests` và không chứa credential.

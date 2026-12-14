# AGENTS.md

Hướng dẫn làm việc trong repo `ZeffStudioFrameWork` (Unity UPM Package: `com.zeffstudio.framework`).

## Tài liệu bàn giao framework
- Đọc trước [docs/FRAMEWORK_HANDOFF.md](docs/FRAMEWORK_HANDOFF.md) để nắm kiến trúc, bảng module, quyền sở hữu tài nguyên, trạng thái kiểm thử và bước tiếp theo.

## Quy ước chính
- Tương thích **Unity 2022.3 LTS+ / Unity 6 (C# 9.0)** và **Addressables 1.21+ / 2.x**.
- Hỗ trợ cả **C# `Task`** và **`UniTask`**, tách biệt bằng flag biên dịch `ZEFF_UNITASK` (và cờ tắt chủ động `ZEFF_DISABLE_UNITASK`):
  - Core assemblies (`Common`, `Addressables`, `Pooling`, `Audio`, `Bootstrap`) **không** tham chiếu `UniTask` trực tiếp để luôn biên dịch sạch khi project không cài UniTask.
  - Mọi API `UniTask` nằm trong `Runtime/UniTask/` (`ZeffStudio.Framework.UniTask.asmdef` với `defineConstraints: ["ZEFF_UNITASK", "!ZEFF_DISABLE_UNITASK"]` và bọc `#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK`).
- Không dùng Singleton global cho các runtime service. Khởi tạo và dọn dẹp tường minh qua `FrameworkServices` / `FrameworkBootstrap`.
- Giữ rõ quyền sở hữu tài nguyên: mọi đường load/instantiate Addressables phải trả về lease (`AssetLease<T>` / `InstanceLease`) và có đường release tương ứng.
- Chỉ thêm code vào `Runtime/Common/` khi nhiều module cùng dùng; tránh lớp gom chung kiểu `GameUtils`, `GlobalManager`, `Helper`.
- Mọi file và thư mục ngoài dotfile (`.gitignore`, `.git`) và thư mục kết thúc bằng `~` (`Samples~/`) **bắt buộc** phải có file `.meta` (`fileFormatVersion: 2`, GUID 32 ký tự hex duy nhất) được commit cùng repo, vì Unity mount Git UPM package ở chế độ immutable (`Library/PackageCache`) và sẽ bỏ qua mọi asset thiếu `.meta`.
- Cập nhật `docs/FRAMEWORK_HANDOFF.md` ngay khi thay đổi thiết kế, thêm module hoặc xác nhận kết quả test trong Unity Editor.

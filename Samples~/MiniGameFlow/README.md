# Mini Game Flow Sample (`v0.7.0`)

Sample tích hợp xuyên suốt các module từ Đợt 1 đến Đợt 6 trong cùng một flow game nhỏ:

1. Đặt `FrameworkBootstrap` trong scene và bật **`Enable In Game Debug Overlay`** (phím `` ` `` hoặc chạm góc trên-trái 3 lần trên mobile).
2. Thêm một GameObject gắn `MiniGameFlowController`, kéo `FrameworkBootstrap` vào ô `bootstrap`.
3. (Tùy chọn) Gán `fadeOverlay` (`CanvasGroup`), `bgmTrackA`/`bgmTrackB` (`AudioCue`), `engineLoopSfx` + `movingAudioTarget` (3D follow SFX), `avatarUrl` + `avatarImage` (`RawImage` để thử `TextureLease`).
4. Nhấn **Play**:
   - Xem `Window -> Zeff Studio -> Framework Debugger` hoặc nhấn phím `` ` `` để mở **In-Game Debug Overlay** (tab `Overview`, `Logs`, `Actions`).
   - Gọi `SaveHighScore(999)` từ Inspector context / button UI để ghi save mã hóa AES-256 + HMAC (`ProtectedSaveStorage`) và bắn sự kiện `Analytics` kèm breadcrumb.
   - Khi stop Play Mode hoặc destroy object, `_leases.Dispose()` tự giải phóng `TextureLease`, `RedDot` binding và hủy `CancellationTokenSource` sạch sẽ.

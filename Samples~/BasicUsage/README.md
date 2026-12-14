# Basic Usage Sample

Hướng dẫn thử nhanh trong Unity Editor:

1. Tạo một Scene mới (hoặc dùng Bootstrap scene có sẵn) và thêm một GameObject gắn component `FrameworkBootstrap`.
2. (Tùy chọn) Tạo asset `AudioConfig` qua `Assets -> Create -> Zeff Studio -> Framework -> Audio Config`, gán `AudioMixer` / `AudioMixerGroup` rồi kéo vào `FrameworkBootstrap`.
3. Tạo một GameObject gắn `FrameworkSampleController`, kéo `FrameworkBootstrap` vào ô `bootstrap`.
4. Tạo prefab có gắn `PooledProjectileExample`, đánh dấu là Addressable, rồi kéo vào `projectilePrefabRef`.
5. Tạo hai `AudioCue` (`Assets -> Create -> Zeff Studio -> Framework -> Audio Cue`) cho BGM và SFX (có thể dùng `directClip` hoặc `addressableClip`) rồi kéo vào `FrameworkSampleController`.
6. Nhấn **Play**, mở cửa sổ **`Window -> Zeff Studio -> Framework Debugger`** để quan sát trực tiếp:
   - Tab **Addressables**: Lease đang được giữ và tự động release khi rời scene / stop Play Mode.
   - Tab **Pooling**: Số lượng `Active / Idle` của `[Pool] SampleProjectile` và `[Pool] SFX AudioSources`.
   - Tab **Audio**: Kéo slider Master/Music/SFX, theo dõi BGM và SFX đang phát.
7. Để kiểm tra tách biệt **Task vs UniTask**:
   - Không cài UniTask -> mặc định dùng `Task`.
   - Cài `com.cysharp.unitask` (hoặc bật flag qua `Tools -> Zeff Studio -> Async Flag -> Toggle ZEFF_UNITASK`) -> `ZeffStudio.Framework.UniTask` tự kích hoạt và sample dùng nhánh `UniTask`.

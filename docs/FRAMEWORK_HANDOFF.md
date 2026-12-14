# Zeff Studio Framework — Handoff

## 1. Mục đích và phạm vi framework

`com.zeffstudio.framework` là Unity UPM package cung cấp các hệ thống runtime nền tảng dùng chung cho project Unity (**Unity 2022.3 LTS+ / Unity 6**, **C# 9.0**, **Addressables 1.21+ / 2.x**):

- **Common**: Tiện ích tối thiểu dùng chung nhiều module (`FrameworkLogger`, `LeaseBag`, `SceneCancellationScope`, `AsyncBackendInfo`). Không có lớp gom chung kiểu `GameUtils` / `GlobalManager` / `Helper`.
- **Addressables**: Quản lý load/instantiate với quyền sở hữu tường minh (`AssetLease<T>`, `InstanceLease`), xử lý an toàn load lỗi, hủy giữa chừng / rời scene và nhiều caller dùng chung một asset.
- **Pooling**: `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry` và `PoolConfig` (`ScriptableObject`), quy định rõ state reset (`IPoolable`), chống trả hai lần (double-return) và đóng pool an toàn trước khi giải phóng tài nguyên Addressables.
- **Audio**: Tách riêng `MusicPlayer` (BGM + crossfade) và `SfxPlayer` (dùng pooled `AudioSource`), tích hợp `AudioMixer` / `AudioConfig` / `AudioCue` (`ScriptableObject`), tái sử dụng được `AudioSource` có sẵn, chỉ trả source khi phát xong hoặc dừng và giữ `AudioClip` Addressables tới khi mọi lượt phát kết thúc.
- **Bootstrap**: Composition root tường minh (`FrameworkServices`, `FrameworkBootstrap`), không dùng Singleton global.
- **UniTask Integration**: Hỗ trợ song song cả **C# `Task`** và **`UniTask`**, tách biệt bằng cờ biên dịch `ZEFF_UNITASK` (và cờ tắt chủ động `ZEFF_DISABLE_UNITASK`).
- **Editor Tools**: Cửa sổ hướng dẫn tự mở khi mở project `Window -> Zeff Studio -> Getting Started Guide` (có nút `Không hiện lại nữa` lưu theo project), cửa sổ debug Play Mode `Window -> Zeff Studio -> Framework Debugger`, custom Inspector `AudioCueEditor`, menu bật/tắt cờ `Tools -> Zeff Studio -> Async Flag`.

### Kết quả khảo sát repo ban đầu
- Repo `hoangndgcs18383/ZeffStudioFrameWork` ban đầu hoàn toàn trống (chưa có commit, chưa có `ProjectSettings/ProjectVersion.txt`, `Packages/manifest.json`, `.asmdef`, script cũ hay `AGENTS.md`).
- Không có caller/hệ thống cũ cần giữ tương thích ngược. Framework được xây theo chuẩn UPM package ở root để có thể cài vào nhiều Unity project qua Git URL hoặc local path.

---

## 2. Bảng các module

| Module | Trạng thái | Entry point | File chính | Điểm khởi tạo | Nơi dọn dẹp |
| --- | --- | --- | --- | --- | --- |
| **Common** | Hoàn tất (đã test bằng `dotnet`) | `FrameworkLogger`, `LeaseBag`, `SceneCancellationScope`, `AsyncBackendInfo` | `Runtime/Common/Diagnostics/FrameworkLogger.cs`<br>`Runtime/Common/Lifecycle/LeaseBag.cs`<br>`Runtime/Common/Lifecycle/SceneCancellationScope.cs`<br>`Runtime/Common/Async/AsyncBackendInfo.cs` | `FrameworkServices` tạo `FrameworkLogger`; caller tự tạo `LeaseBag` / `SceneCancellationScope` | Caller gọi `Dispose()` (thường trong `OnDestroy`) |
| **Addressables** | Hoàn tất (đã test bằng `dotnet`) | `AddressablesAssetLoader`, `AssetLease<T>`, `InstanceLease` | `Runtime/Addressables/AddressablesAssetLoader.cs`<br>`Runtime/Addressables/AssetLease.cs`<br>`Runtime/Addressables/AddressablesBackend.cs`<br>`Runtime/Addressables/PendingAddressablesOperation.cs`<br>`Runtime/Addressables/AddressablesLoadTypes.cs` | `FrameworkServices` khởi tạo **đầu tiên** (thứ tự 1) | `FrameworkServices.Dispose()` dọn **cuối cùng** (thứ tự 3); caller release từng lease sớm hơn qua `lease.Release()` / `LeaseBag` |
| **Pooling** | Hoàn tất (đã test bằng `dotnet`) | `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry`, `PoolConfig`, `IPoolable` | `Runtime/Pooling/ObjectPool.cs`<br>`Runtime/Pooling/ComponentPool.cs`<br>`Runtime/Pooling/AddressablesPrefabPool.cs`<br>`Runtime/Pooling/PoolRegistry.cs`<br>`Runtime/Pooling/PoolContracts.cs`<br>`Runtime/Pooling/PoolConfig.cs` | `FrameworkServices` khởi tạo `PoolRegistry` **thứ 2** (sau Addressables); caller tạo pool qua `PoolRegistry` hoặc `new` | `PoolRegistry.DisposePoolsForScene(scene)` khi scene unload, `pool.Dispose()`, và `FrameworkServices.Dispose()` (thứ tự 2) |
| **Audio** | Hoàn tất (đã test bằng `dotnet`) | `AudioService`, `MusicPlayer`, `SfxPlayer`, `AudioVolumeController`, `AudioConfig`, `AudioCue`, `PooledAudioSource` | `Runtime/Audio/AudioService.cs`<br>`Runtime/Audio/MusicPlayer.cs`<br>`Runtime/Audio/SfxPlayer.cs`<br>`Runtime/Audio/AudioVolumeController.cs`<br>`Runtime/Audio/AudioSourceAdapter.cs`<br>`Runtime/Audio/AudioConfig.cs`<br>`Runtime/Audio/AudioCue.cs`<br>`Runtime/Audio/AudioPlayTypes.cs` | `FrameworkServices` khởi tạo `AudioService` **thứ 3** (sau Addressables và PoolRegistry) | `FrameworkServices.Dispose()` dọn **đầu tiên** (thứ tự 1) trước Pooling và Addressables |
| **Bootstrap** | Hoàn tất (đã test bằng `dotnet`) | `FrameworkServices`, `FrameworkBootstrap` | `Runtime/Bootstrap/FrameworkServices.cs`<br>`Runtime/Bootstrap/FrameworkBootstrap.cs` | `FrameworkBootstrap.Awake()` (hoặc khởi tạo trực tiếp `new FrameworkServices(...)` trong DI container) | `FrameworkBootstrap.OnDestroy()` -> `FrameworkServices.Dispose()` |
| **UniTask** | Hoàn tất (đã test bằng `dotnet` cả bật/tắt flag) | `AddressablesUniTaskExtensions`, `PoolUniTaskExtensions`, `AudioUniTaskExtensions` | `Runtime/UniTask/AddressablesUniTaskExtensions.cs`<br>`Runtime/UniTask/PoolUniTaskExtensions.cs`<br>`Runtime/UniTask/AudioUniTaskExtensions.cs` | Extension methods tĩnh, chỉ biên dịch khi `ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` | Dùng chung vòng đời với service gốc |
| **Editor** | Hoàn tất (đã kiểm tra biên dịch với `UNITY_EDITOR`, chờ kiểm tra UI trong Unity Editor) | `FrameworkWelcomeWindow`, `FrameworkDebuggerWindow`, `AudioCueEditor`, `AsyncFlagMenuItems` | `Editor/FrameworkWelcomeWindow.cs`<br>`Editor/FrameworkDebuggerWindow.cs`<br>`Editor/AudioCueEditor.cs`<br>`Editor/AsyncFlagMenuItems.cs` | Tự mở 1 lần/phiên khi mở project (UI Toolkit 2 cột, Dark/Light skin, có nút `Không hiện lại nữa`), hoặc mở lại qua `Window -> Zeff Studio -> Getting Started Guide` / `Framework Debugger` | Tự dọn khi đóng cửa sổ Editor |

---

## 3. Ví dụ ngắn cho mỗi luồng đã triển khai

### 3.1. Khởi tạo & truyền service (không Singleton)
```csharp
// Đặt FrameworkBootstrap trong scene khởi động, rồi kéo tham chiếu vào controller hoặc đăng ký vào DI container.
FrameworkServices services = bootstrap.Services;
```

### 3.2. Addressables: Load / Release kèm hủy theo vòng đời scene
```csharp
private readonly LeaseBag _leases = new LeaseBag();

async Task LoadIconAsync(FrameworkServices services, AssetReferenceT<Sprite> iconRef, Scene ownerScene, CancellationToken destroyCt)
{
    using SceneCancellationScope scope = SceneCancellationScope.CreateForScene(ownerScene, destroyCt);

    // Chế độ Task (luôn khả dụng):
    AssetLease<Sprite> lease = _leases.Add(await services.Addressables.LoadAssetAsync<Sprite>(iconRef, scope.Token));
    image.sprite = lease.Asset;
}

void OnDestroy()
{
    _leases.Dispose(); // Tự động gọi lease.Release() theo thứ tự LIFO.
}
```

### 3.3. Addressables + UniTask (khi bật `ZEFF_UNITASK` và không đặt `ZEFF_DISABLE_UNITASK`)
```csharp
#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.UniTaskIntegration;

async UniTask LoadWithUniTaskAsync(FrameworkServices services, AssetReferenceT<Sprite> iconRef, CancellationToken ct)
{
    AssetLease<Sprite> lease = _leases.Add(await services.Addressables.LoadAssetUniTaskAsync<Sprite>(iconRef, ct));
    image.sprite = lease.Asset;
}
#endif
```

### 3.4. Pooling với Prefab Addressables
```csharp
// Tạo pool gắn vòng đời với scene hiện tại (tự đóng khi scene unload qua FrameworkBootstrap):
AddressablesPrefabPool<PooledProjectileExample> pool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(
    projectilePrefabRef,
    new PoolOptions { PoolName = "[Pool] Projectile", MaxSize = 32 },
    ownerScene: gameObject.scene);

await pool.PrewarmAsync(8, ct); // Hoặc pool.PrewarmUniTaskAsync(8, ct) khi bật ZEFF_UNITASK

PooledProjectileExample bullet = pool.Rent(spawnPos, spawnRot);
// ... khi dùng xong:
pool.Return(bullet); // Trả lần 2 sẽ bị chặn và ghi cảnh báo (hoặc throw nếu bật ThrowException).

// Khi đóng pool: tự xử lý active + idle instances TRƯỚC, rồi mới release AssetLease<GameObject>.
pool.Dispose();
```

### 3.5. Audio: Nhạc nền (Music) và Hiệu ứng (SFX)
```csharp
// Điều chỉnh volume (tự đồng bộ AudioMixer nếu có, hoặc fallback tuyến tính nếu chưa gắn mixer):
services.Audio.Volume.SetMasterVolume(0.8f);
services.Audio.Volume.SetMusicVolume(0.6f);
services.Audio.Volume.SetSfxVolume(1.0f);

// Phát BGM với crossfade (clip cũ chỉ được release sau khi fade-out xong):
await services.Audio.Music.PlayCueAsync(battleMusicCue, cancellationToken: ct);
services.Audio.Music.Stop(fadeOutSeconds: 0.5f);

// Phát SFX từ pool (AudioSource chỉ trả về pool khi phát xong hoặc bị dừng;
// clip Addressables được giữ tới khi mọi lượt phát trùng clip đều kết thúc):
AudioPlaybackHandle sfxHandle = await services.Audio.Sfx.PlayCueAsync(explosionCue, hitPoint, ct);
sfxHandle.Stop(); // Dừng sớm (tự giải phóng clip lease & trả AudioSource về pool).
```

*(Xem ví dụ đầy đủ chạy được trong `Samples~/BasicUsage/FrameworkSampleController.cs` và `Samples~/BasicUsage/PooledProjectileExample.cs`.)*

---

## 4. Bảng quyền sở hữu tài nguyên

| Tài nguyên | Ai tạo / load | Ai giữ tham chiếu | Ai release / dispose | Khi nào thực hiện |
| --- | --- | --- | --- | --- |
| `AssetLease<T>` (caller trực tiếp) | `AddressablesAssetLoader.LoadAssetAsync` / `LoadAssetUniTaskAsync` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `lease.Release()` hoặc `LeaseBag.Dispose()` (fallback: `AddressablesAssetLoader.Dispose()`) | Ngay khi caller không dùng asset nữa / `OnDestroy` / đổi scene |
| `InstanceLease` | `AddressablesAssetLoader.InstantiateAsync` / `InstantiateUniTaskAsync` | Caller | Caller gọi `lease.Release()` (`Addressables.ReleaseInstance`) | Khi hủy object / `OnDestroy` / đổi scene |
| Handle Addressables đang load giữa chừng khi caller hủy | `AddressablesAssetLoader.BeginLoadAsset` / `BeginInstantiate` | `PendingAddressablesOperation<T>` | `AddressablesAssetLoader` tự động release trong callback `op.OnCompleted` | Ngay thời điểm thao tác Addressables gốc hoàn tất |
| Prefab `AssetLease<GameObject>` trong `AddressablesPrefabPool<T>` | `AddressablesPrefabPool<T>` tải 1 lần qua `AddressablesAssetLoader` | `AddressablesPrefabPool<T>` | `AddressablesPrefabPool<T>.Dispose()` | **Sau khi** đã xử lý và hủy toàn bộ active instances + idle instances + container |
| Pooled instances (`ComponentPool` / `AddressablesPrefabPool`) | Pool tạo khi `Prewarm` hoặc `Rent` | Caller giữ khi đang active; Pool giữ trong `_idleStack` khi idle | Caller gọi `Return(item)`; Pool gọi `Destroy` khi vượt `MaxSize` hoặc `Dispose()` | `Return` lúc dùng xong; `Dispose` lúc đóng pool / unload scene / shutdown |
| `AudioClip` `AssetLease<AudioClip>` của BGM | `MusicPlayer.BeginPlayAddressable` | `MusicPlayer` (`ChannelState` active & fading-out) | `MusicPlayer` | Khi bài nhạc dừng hẳn, bị thay thế sau khi crossfade fade-out xong, bị hủy giữa chừng lúc đang load, hoặc `MusicPlayer.Dispose()` |
| `AudioClip` `AssetLease<AudioClip>` của SFX | `SfxPlayer.BeginPlayAddressable` (mỗi lượt phát sở hữu 1 lease độc lập) | `SfxPlayer` (`ActivePlayback`) | `SfxPlayer.CompleteAndRecycleAt` | Chỉ sau khi lượt phát đó tự phát xong (`!IsPlaying && !IsPaused && !AudioListener.pause`) hoặc bị gọi `Stop()` / `StopAll()` / `Dispose()`. Với nhiều lượt phát cùng clip, Addressables chỉ unload khi lượt phát cuối cùng release lease |
| Pooled `AudioSource` (`PooledAudioSource`) | `AudioService` tạo pool (dùng prefab có sẵn nếu truyền vào `AudioHostOptions`) | `SfxPlayer` khi đang phát; `_sfxSourcePool` khi idle | `SfxPlayer` trả về pool khi phát xong/dừng; `AudioService.Dispose()` hủy pool & root | Sau khi `Stop()` + `clip = null` + release `ClipLease` |

---

## 5. Quyết định thiết kế đáng giữ và lý do

1. **Không làm cache/refcount thứ hai trong `AddressablesAssetLoader`**:
   - Unity Addressables (`ResourceManager`) đã có sẵn cơ chế reference counting theo từng `AsyncOperationHandle`.
   - Mỗi lời gọi tạo 1 handle độc lập (`Addressables.LoadAssetAsync<T>(key)`) — tuyệt đối **không** gọi `AssetReference.LoadAssetAsync()` trực tiếp vì `AssetReference` chỉ giữ 1 handle nội bộ duy nhất và sẽ lỗi khi nhiều caller load cùng lúc.
2. **Tách `Task` và `UniTask` bằng cờ `ZEFF_UNITASK` + assembly riêng `ZeffStudio.Framework.UniTask.asmdef`**:
   - Unity `.asmdef` sẽ báo lỗi compile nếu tham chiếu tới `"UniTask"` khi project không cài UniTask.
   - Core assemblies chỉ dùng `System.Threading.Tasks.Task` và expose primitive callback không cấp phát `Task` (`PendingAddressablesOperation<T>`, `BeginEnsurePrefabLoaded`, `BeginPlayAddressable`).
   - `ZeffStudio.Framework.UniTask.asmdef` dùng `versionDefines` (`com.cysharp.unitask` -> `ZEFF_UNITASK`) + `defineConstraints: ["ZEFF_UNITASK", "!ZEFF_DISABLE_UNITASK"]` và bọc `#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` trong từng file.
   - Nhờ vậy: project không cài UniTask biên dịch sạch 100% với `Task`; project cài UniTask dùng được đồng thời cả `Task` lẫn `UniTask` (zero `Task` allocation); và có thể tắt chủ động bằng `ZEFF_DISABLE_UNITASK`.
3. **Thứ tự Rent/Return của Pooling**:
   - Lúc `Rent`: áp dụng parent + position/rotation + `SetActive(true)` **trước** khi gọi `IPoolable.OnRentFromPool()` (đảm bảo `StartCoroutine` hoặc đọc `transform.position` trong `OnRentFromPool` hoạt động đúng).
   - Lúc `Return`: gọi `IPoolable.OnReturnToPool()` khi GameObject vẫn active, sau đó mới `SetActive(false)` và đưa về container.
   - Dùng song song `HashSet<T>` cho `_activeLookup` và `_idleLookup` để phát hiện double-return và foreign-object trong O(1).
4. **Chống lỗi phổ biến của Audio trong Unity**:
   - **Chống double-attenuation với `AudioMixer`**: khi `AudioMixer` + `AudioMixerGroup` + tên exposed parameter đã cấu hình, `AudioVolumeController` để mixer giảm âm và trả `MusicSourceScale / SfxSourceScale = 1f`. Khi chưa cấu hình mixer, tự fallback nhân tuyến tính lên `AudioSource.volume`.
   - **Chống thu hồi nhầm `AudioSource` khi pause**: `SfxPlayer.Tick()` không trả source khi `playback.IsPaused` hoặc `AudioListener.pause == true`.
   - **Generational `AudioPlaybackHandle`**: mỗi lượt phát có `PlaybackId` tăng dần nên giữ handle cũ sau khi source đã được tái sử dụng cho âm thanh khác sẽ không bao giờ dừng nhầm âm thanh mới.
5. **Không Singleton runtime, vẫn debug được trong Editor**:
   - `FrameworkServices` được truyền/inject tường minh. `FrameworkDebugRegistry` chỉ đăng ký dưới `#if UNITY_EDITOR` để cửa sổ `FrameworkDebuggerWindow` quan sát trực tiếp trong Play Mode.

---

## 6. Cách kiểm tra trong Editor, kết quả thực tế và phần chưa kiểm tra

### 6.1. Đã kiểm tra trong môi trường hiện tại (Linux VM không có Unity Editor)
- **Kiểm tra JSON (`jq empty`)**: 10/10 file (`package.json` và 9 file `.asmdef`) hợp lệ 100%.
- **Biên dịch C# 9.0 nghiêm ngặt (`TreatWarningsAsErrors=true`, `.NET SDK 8/10`) + chạy bộ unit test (dùng Unity/Addressables/UniTask stubs)** trên cả 3 cấu hình cờ:
  1. **Mode A (`Task only`, không `ZEFF_UNITASK`, không `UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error — **15/15 test PASS**.
  2. **Mode B (`ZEFF_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error (gồm toàn bộ `Runtime/`, `Runtime/UniTask/`, `Editor/`, `Samples~/`, `Tests/`) — **16/16 test PASS** (bao gồm `UniTaskIntegrationTests`).
  3. **Mode C (`ZEFF_UNITASK;ZEFF_DISABLE_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error, xác nhận `AsyncBackendInfo.IsUniTaskEnabled == false` — **15/15 test PASS**.
- Các luồng đã được unit test xác nhận tự động:
  - Addressables: Load/Release, double-release idempotent, load failure release handle, hủy giữa chừng (cancel/scene-leave) giải phóng handle ngay khi op xong, nhiều caller dùng chung 1 asset giữ lease độc lập, Instantiate & `Dispose()` dọn cả active lẫn in-flight.
  - Pooling: Rent/Return, reset `IPoolable`, chặn double-return (cả `LogWarningAndIgnore` lẫn `ThrowException`), `AddressablesPrefabPool` gộp concurrent load thành 1 lần tải, `Dispose()` hủy toàn bộ active + idle **trước** khi release `AssetLease<GameObject>`, và `Dispose()` khi prefab đang load vẫn release handle an toàn.
  - Audio: Công thức linear->dB & fallback volume khi không có mixer, `MusicPlayer` giữ clip cũ trong suốt crossfade cho tới khi fade-out xong và hủy track cũ nếu đổi track giữa chừng, `SfxPlayer` không trả source khi đang phát / đang pause / `AudioListener.pause`, chỉ trả source + release clip lease khi phát xong hoặc dừng, nhiều SFX trùng clip giữ clip tới khi lượt phát cuối kết thúc.
  - Common & Bootstrap: `LeaseBag` LIFO & auto-dispose khi thêm sau khi đã dispose, `SceneCancellationScope`, `FrameworkServices.Dispose()` dọn đúng thứ tự `Audio -> Pools -> Addressables`.

- **Đã kiểm tra biên dịch thực tế trên Unity Editor (phản hồi người dùng)**:
  - Toàn bộ `Runtime/`, `Editor/`, `Samples~/` biên dịch sạch (0 lỗi).
  - Phát hiện và đã sửa toàn bộ 12 vị trí `new AudioClip { name = ... }` (`CS1729`) trong `Tests/Runtime/` (`AddressablesAssetLoaderTests.cs`, `AudioTests.cs`, `UniTaskIntegrationTests.cs`) sang `TestAssetFactory.CreateAudioClip(...)` dùng `AudioClip.Create(name, 1, 1, 44100, false)`.
  - Phát hiện cài package qua Git URL (`Library/PackageCache` immutable) bị trống do thiếu file `.meta`; đã tạo và commit đầy đủ 66 file `.meta` (`fileFormatVersion: 2`, GUID 32-hex duy nhất) cho mọi thư mục và file (trừ dotfile và `Samples~/`).
  - Nâng cấp `FrameworkWelcomeWindow` sang **UI Toolkit (`UnityEngine.UIElements`)** hỗ trợ cả Dark/Light skin, thanh điều hướng trái, sơ đồ kiến trúc trực quan, code block tô màu cú pháp + nút Copy và thanh chân `Không hiện lại nữa`.

### 6.2. Cách kiểm tra thực tế trong Unity Editor (phần CHƯA kiểm tra vì môi trường không có Unity Editor)
1. Cài package vào một Unity project (Unity 2022.3 LTS hoặc Unity 6) qua **Package Manager -> Add package from disk...** (chọn `package.json`) hoặc Git URL.
2. Cài `com.unity.addressables` (1.21+ hoặc 2.x) và mở **Window -> General -> Test Runner -> PlayMode**, chạy toàn bộ tests trong `ZeffStudio.Framework.Tests`.
3. Import sample **Basic Usage** từ Package Manager và làm theo `Samples~/BasicUsage/README.md`:
   - Mở **Window -> Zeff Studio -> Framework Debugger** trong Play Mode và xác nhận:
     - Chuyển scene khi đang load Addressables -> không rò rỉ handle (đối chiếu thêm với **Addressables Event Viewer**).
     - Pool `AddressablesPrefabPool` đổi scene -> active & idle instances bị hủy trước khi refcount prefab về 0 trong Event Viewer.
     - Phát BGM crossfade + nhiều SFX trùng clip Addressables -> `AudioMixer` đổi âm lượng đúng, `AudioSource` chỉ trả về pool sau khi clip phát hết, refcount `AudioClip` về 0 sau khi lượt phát cuối kết thúc.
4. Cài `com.cysharp.unitask` (UPM) -> xác nhận `ZeffStudio.Framework.UniTask` và `ZeffStudio.Framework.UniTask.Tests` tự kích hoạt nhờ `versionDefines`, chạy lại Test Runner để xác nhận UniTask thật.
5. Thử `Tools -> Zeff Studio -> Async Flag -> Toggle ZEFF_DISABLE_UNITASK` -> xác nhận project biên dịch sạch ở chế độ chỉ dùng `Task` dù UniTask vẫn đang cài.

---

## 7. Việc còn lại, bước tiếp theo và file nên đọc đầu tiên

### Việc còn lại / mở rộng gợi ý
- [ ] Xác nhận thực tế trong Unity Editor 2022.3 LTS và Unity 6 (Addressables Event Viewer, AudioMixer routing, PlayMode Test Runner, real UniTask UPM integration).
- [ ] (Tùy chọn theo nhu cầu game thực tế) Thêm persistence lưu/nạp cấu hình âm lượng (JSON/PlayerPrefs) ở tầng game app, gọi vào `AudioVolumeController`.
- [ ] (Tùy chọn) Thêm scene-loading helper trên Addressables (`LoadSceneAsync` / `UnloadSceneAsync`) nếu project chuyển sang load scene bằng Addressables.

### File agent nên đọc đầu tiên ở phiên làm việc sau
1. `docs/FRAMEWORK_HANDOFF.md` (file này)
2. `AGENTS.md`
3. `Runtime/Bootstrap/FrameworkServices.cs` (điểm nối toàn bộ module và thứ tự khởi tạo/dọn dẹp)
4. Module cụ thể cần chỉnh sửa (`Runtime/Addressables/AddressablesAssetLoader.cs`, `Runtime/Pooling/AddressablesPrefabPool.cs`, `Runtime/Audio/SfxPlayer.cs`, `Runtime/UniTask/`)

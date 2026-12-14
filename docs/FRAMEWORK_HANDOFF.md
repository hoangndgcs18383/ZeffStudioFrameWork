# Zeff Studio Framework — Handoff

## 1. Mục đích và phạm vi framework

`com.zeffstudio.framework` là Unity UPM package cung cấp các hệ thống runtime nền tảng dùng chung cho project Unity (**Unity 2022.3 LTS+ / Unity 6**, **C# 9.0**, **Addressables 1.21+ / 2.x**):

- **Common**: Tiện ích tối thiểu dùng chung nhiều module (`FrameworkLogger`, `LeaseBag`, `SceneCancellationScope`, `AsyncBackendInfo`). Không có lớp gom chung kiểu `GameUtils` / `GlobalManager` / `Helper`.
- **Messaging**: Typed `EventBus` theo instance (không `static event`), hỗ trợ `struct` event ít GC, priority giảm dần, an toàn re-entrancy và trả về `EventSubscription` (`IDisposable`) dùng trực tiếp với `LeaseBag`.
- **Save**: `SaveService` lưu JSON có phiên bản (`SaveEnvelope`), ghi nguyên tử (`.tmp -> replace`) kèm bản dự phòng `.bak` (`AtomicFileSaveStorage`), tự khôi phục từ `.bak` khi file chính hỏng, hỗ trợ `ISaveMigration` nối chuỗi nâng cấp schema, chống path traversal và có `AudioSettingsSaveAdapter` (đặt ở `Bootstrap`) nối với `AudioVolumeController`.
- **Addressables**: Quản lý load/instantiate với quyền sở hữu tường minh (`AssetLease<T>`, `InstanceLease`), xử lý an toàn load lỗi, hủy giữa chừng / rời scene và nhiều caller dùng chung một asset.
- **Pooling**: `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry` và `PoolConfig` (`ScriptableObject`), quy định rõ state reset (`IPoolable`), chống trả hai lần (double-return) và đóng pool an toàn trước khi giải phóng tài nguyên Addressables.
- **Audio**: Tách riêng `MusicPlayer` (BGM + crossfade) và `SfxPlayer` (dùng pooled `AudioSource`), tích hợp `AudioMixer` / `AudioConfig` / `AudioCue` (`ScriptableObject`), tái sử dụng được `AudioSource` có sẵn, chỉ trả source khi phát xong hoặc dừng và giữ `AudioClip` Addressables tới khi mọi lượt phát kết thúc.
- **SceneFlow**: Điều phối chuyển scene cho cả `SceneManager` lẫn `Addressables.LoadSceneAsync` (`SceneLease`), báo tiến độ (`IProgress<float>` / `ISceneTransition`), đảm bảo `PoolRegistry.DisposePoolsForScene` chạy **trước** khi unload scene và tự unload scene cộng thêm nếu bị hủy giữa chừng lúc đang load.
- **UI**: `UIManager` & `UIViewBase` quản lý view theo tầng (`Hud`, `Screen`, `Popup`, `Overlay`, `Loading`), giữ `InstanceLease` của cả view đang mở lẫn view `Pooled`, xử lý vòng đời `OnViewCreated` / `OnShowAsync` / `OnFocus` / `OnBlur` / `OnHideAsync`, khóa input khi đang chạy transition và xử lý nút Back (`Overlay -> Popup -> Screen`).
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
| **Messaging** | Hoàn tất (đã test bằng `dotnet`) | `EventBus`, `EventSubscription` | `Runtime/Messaging/EventBus.cs` | `FrameworkServices` khởi tạo **thứ 1** | `FrameworkServices.Dispose()` dọn **cuối cùng** (thứ tự 6); caller dispose từng `EventSubscription` / `LeaseBag` |
| **Save** | Hoàn tất (đã test bằng `dotnet`) | `SaveService`, `AtomicFileSaveStorage`, `UnityJsonSaveSerializer`, `ISaveMigration`, `SaveEnvelope`, `SaveLoadResult<T>` | `Runtime/Save/SaveContracts.cs`<br>`Runtime/Save/AtomicFileSaveStorage.cs`<br>`Runtime/Save/UnityJsonSaveSerializer.cs`<br>`Runtime/Save/SaveService.cs` | `FrameworkServices` khởi tạo **thứ 2** | Stateless ngoài `_ioLock`; caller dispose handle `AttachAutoSave` (trong `Bootstrap`) |
| **Addressables** | Hoàn tất (đã test bằng `dotnet`) | `AddressablesAssetLoader`, `AssetLease<T>`, `InstanceLease` | `Runtime/Addressables/AddressablesAssetLoader.cs`<br>`Runtime/Addressables/AssetLease.cs`<br>`Runtime/Addressables/AddressablesBackend.cs`<br>`Runtime/Addressables/PendingAddressablesOperation.cs`<br>`Runtime/Addressables/AddressablesLoadTypes.cs` | `FrameworkServices` khởi tạo **thứ 3** | `FrameworkServices.Dispose()` dọn **thứ 5**; caller release từng lease sớm hơn qua `lease.Release()` / `LeaseBag` |
| **Pooling** | Hoàn tất (đã test bằng `dotnet`) | `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry`, `PoolConfig`, `IPoolable` | `Runtime/Pooling/ObjectPool.cs`<br>`Runtime/Pooling/ComponentPool.cs`<br>`Runtime/Pooling/AddressablesPrefabPool.cs`<br>`Runtime/Pooling/PoolRegistry.cs`<br>`Runtime/Pooling/PoolContracts.cs`<br>`Runtime/Pooling/PoolConfig.cs` | `FrameworkServices` khởi tạo `PoolRegistry` **thứ 4** (sau Addressables) | `PoolRegistry.DisposePoolsForScene(scene)` khi scene unload, `pool.Dispose()`, và `FrameworkServices.Dispose()` (thứ tự 4) |
| **Audio** | Hoàn tất (đã test bằng `dotnet`) | `AudioService`, `MusicPlayer`, `SfxPlayer`, `AudioVolumeController`, `AudioConfig`, `AudioCue`, `PooledAudioSource` | `Runtime/Audio/AudioService.cs`<br>`Runtime/Audio/MusicPlayer.cs`<br>`Runtime/Audio/SfxPlayer.cs`<br>`Runtime/Audio/AudioVolumeController.cs`<br>`Runtime/Audio/AudioSourceAdapter.cs`<br>`Runtime/Audio/AudioConfig.cs`<br>`Runtime/Audio/AudioCue.cs`<br>`Runtime/Audio/AudioPlayTypes.cs` | `FrameworkServices` khởi tạo `AudioService` **thứ 5** (sau Addressables và PoolRegistry) | `FrameworkServices.Dispose()` dọn **thứ 3** trước Pooling và Addressables |
| **SceneFlow** | Hoàn tất (đã test bằng `dotnet`) | `SceneFlowService`, `SceneLease`, `SceneLoadRequest`, `ISceneTransition`, `UnitySceneBackend` | `Runtime/SceneFlow/SceneFlowContracts.cs`<br>`Runtime/SceneFlow/PendingSceneOperation.cs`<br>`Runtime/SceneFlow/SceneLease.cs`<br>`Runtime/SceneFlow/SceneFlowService.cs` | `FrameworkServices` khởi tạo **thứ 6** (sau PoolRegistry) | `FrameworkServices.Dispose()` dọn **thứ 2**; additive scene unload qua `lease.UnloadAsync()` / `Dispose()` |
| **UI** | Hoàn tất (đã test bằng `dotnet`) | `UIManager`, `UIViewBase`, `UIViewHandle`, `IUIView`, `UILayer`, `UIViewLifetime` | `Runtime/UI/UIContracts.cs`<br>`Runtime/UI/UIViewBase.cs`<br>`Runtime/UI/UIManager.cs` | `FrameworkServices` khởi tạo **thứ 7** (sau Addressables) | `FrameworkServices.Dispose()` dọn **đầu tiên** (thứ tự 1) để release toàn bộ `InstanceLease` trước Addressables |
| **Bootstrap** | Hoàn tất (đã test bằng `dotnet`) | `FrameworkServices`, `FrameworkBootstrap`, `AudioSettingsSaveAdapter` | `Runtime/Bootstrap/FrameworkServices.cs`<br>`Runtime/Bootstrap/FrameworkBootstrap.cs`<br>`Runtime/Bootstrap/AudioSettingsSaveAdapter.cs` | `FrameworkBootstrap.Awake()` (hoặc khởi tạo trực tiếp `new FrameworkServices(...)` trong DI container) | `FrameworkBootstrap.OnDestroy()` -> detach auto-save -> `FrameworkServices.Dispose()` |
| **UniTask** | Hoàn tất (đã test bằng `dotnet` cả bật/tắt flag) | `AddressablesUniTaskExtensions`, `PoolUniTaskExtensions`, `AudioUniTaskExtensions`, `SaveUniTaskExtensions`, `SceneFlowUniTaskExtensions`, `UIUniTaskExtensions` | `Runtime/UniTask/AddressablesUniTaskExtensions.cs`<br>`Runtime/UniTask/PoolUniTaskExtensions.cs`<br>`Runtime/UniTask/AudioUniTaskExtensions.cs`<br>`Runtime/UniTask/SaveUniTaskExtensions.cs`<br>`Runtime/UniTask/SceneFlowUniTaskExtensions.cs`<br>`Runtime/UniTask/UIUniTaskExtensions.cs` | Extension methods tĩnh, chỉ biên dịch khi `ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` | Dùng chung vòng đời với service gốc |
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
AddressablesPrefabPool<PooledProjectileExample> pool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(
    projectilePrefabRef,
    new PoolOptions { PoolName = "[Pool] Projectile", MaxSize = 32 },
    ownerScene: gameObject.scene);

await pool.PrewarmAsync(8, ct); // Hoặc pool.PrewarmUniTaskAsync(8, ct) khi bật ZEFF_UNITASK
PooledProjectileExample bullet = pool.Rent(spawnPos, spawnRot);
pool.Return(bullet); // Trả lần 2 sẽ bị chặn và ghi cảnh báo (hoặc throw nếu bật ThrowException).
pool.Dispose();
```

### 3.5. Audio: Nhạc nền (Music) và Hiệu ứng (SFX)
```csharp
services.Audio.Volume.SetMasterVolume(0.8f);
await services.Audio.Music.PlayCueAsync(battleMusicCue, cancellationToken: ct);
AudioPlaybackHandle sfxHandle = await services.Audio.Sfx.PlayCueAsync(explosionCue, hitPoint, ct);
sfxHandle.Stop();
```

### 3.6. Messaging (Typed EventBus)
```csharp
public readonly struct PlayerDamaged { public readonly int Amount; public PlayerDamaged(int a) => Amount = a; }

_leases.Add(services.Events.Subscribe<PlayerDamaged>(e => Debug.Log($"HP -{e.Amount}"), priority: 10));
services.Events.Publish(new PlayerDamaged(25));
// _leases.Dispose() trong OnDestroy tự hủy đăng ký.
```

### 3.7. Save / Load có version, backup `.bak` & AudioSettingsSaveAdapter
```csharp
services.Save.RegisterMigration("profile", new ProfileV1ToV2Migration());
SaveLoadResult<PlayerProfile> loaded = await services.Save.LoadAsync("profile", targetSchemaVersion: 2, () => new PlayerProfile(), persistIfMigrated: true);
// Hoặc UniTask: await services.Save.LoadUniTaskAsync<PlayerProfile>("profile", 2);

// Đồng bộ tự động cấu hình âm lượng:
_leases.Add(AudioSettingsSaveAdapter.AttachAutoSave(services.Save, services.Audio.Volume));
```

### 3.8. SceneFlow (Single / Additive + Progress + Cleanup trước khi unload)
```csharp
SceneLease levelLease = await services.SceneFlow.LoadSceneAsync(
    SceneLoadRequest.FromAddressables("scene/gameplay", LoadSceneMode.Single),
    progress: new Progress<float>(p => loadingBar.value = p),
    transition: fadeTransition,
    cancellationToken: ct);
// Với Additive scene:
await levelLease.UnloadAsync(); // Hoặc levelLease.UnloadUniTaskAsync()
```

### 3.9. UI Stack (Layer, Focus/Blur, Back, Pooled Views)
```csharp
UIViewHandle popup = await services.UI.ShowAsync("ui/confirm_popup", UILayer.Popup, payload: message, lifetime: UIViewLifetime.Pooled, cancellationToken: ct);
// Trong Update: services.UI.TryHandleBack();
await popup.CloseAsync();
```

*(Xem ví dụ đầy đủ chạy được trong `Samples~/BasicUsage/FrameworkSampleController.cs` và `Samples~/BasicUsage/PooledProjectileExample.cs`.)*

---

## 4. Bảng quyền sở hữu tài nguyên

| Tài nguyên | Ai tạo / load | Ai giữ tham chiếu | Ai release / dispose | Khi nào thực hiện |
| --- | --- | --- | --- | --- |
| `EventSubscription` | `EventBus.Subscribe<T>` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `Dispose()` hoặc `EventBus.Dispose()` | Khi rời scene / `OnDestroy` |
| Save files (`.json`, `.tmp`, `.bak`) | `AtomicFileSaveStorage.WriteAtomic` | Ổ đĩa (`persistentDataPath/ZeffSave`) | `SaveService.Delete(slot)` | Khi reset/xóa slot save |
| `AudioSettingsSaveAdapter` subscription | `AttachAutoSave(...)` | Caller / `FrameworkBootstrap` | Caller / `FrameworkBootstrap.OnDestroy()` | Trước `FrameworkServices.Dispose()` |
| `AssetLease<T>` (caller trực tiếp) | `AddressablesAssetLoader.LoadAssetAsync` / `LoadAssetUniTaskAsync` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `lease.Release()` hoặc `LeaseBag.Dispose()` (fallback: `AddressablesAssetLoader.Dispose()`) | Ngay khi caller không dùng asset nữa / `OnDestroy` / đổi scene |
| `InstanceLease` | `AddressablesAssetLoader.InstantiateAsync` / `InstantiateUniTaskAsync` | Caller | Caller gọi `lease.Release()` (`Addressables.ReleaseInstance`) | Khi hủy object / `OnDestroy` / đổi scene |
| `InstanceLease` của UI views | `UIManager.ShowAsync` / `ShowUniTaskAsync` | `UIManager` (active stack hoặc `_pooledViews`) | `UIManager.CloseAsync` (với `DestroyOnClose`), `ClearCachedViews()`, hoặc `UIManager.Dispose()` | Khi đóng view hoặc shutdown (`UI` dispose **trước** `Addressables`) |
| Handle Addressables đang load giữa chừng khi caller hủy | `AddressablesAssetLoader.BeginLoadAsset` / `BeginInstantiate` | `PendingAddressablesOperation<T>` | `AddressablesAssetLoader` tự động release trong callback `op.OnCompleted` | Ngay thời điểm thao tác Addressables gốc hoàn tất |
| `SceneLease` & handle load scene | `SceneFlowService.BeginLoadScene` / `LoadSceneAsync` | Caller & `SceneFlowService._activeLeases` | `SceneFlowService` (`UnloadSceneAsync`, trước lần `Single` tiếp theo, hoặc `Dispose()`) | Khi unload additive scene, chuyển single scene, hủy giữa chừng, hoặc shutdown |
| Prefab `AssetLease<GameObject>` trong `AddressablesPrefabPool<T>` | `AddressablesPrefabPool<T>` tải 1 lần qua `AddressablesAssetLoader` | `AddressablesPrefabPool<T>` | `AddressablesPrefabPool<T>.Dispose()` | **Sau khi** đã xử lý và hủy toàn bộ active instances + idle instances + container |
| Pooled instances (`ComponentPool` / `AddressablesPrefabPool`) | Pool tạo khi `Prewarm` hoặc `Rent` | Caller giữ khi đang active; Pool giữ trong `_idleStack` khi idle | Caller gọi `Return(item)`; Pool gọi `Destroy` khi vượt `MaxSize` hoặc `Dispose()` | `Return` lúc dùng xong; `Dispose` lúc đóng pool / unload scene / shutdown |
| `AudioClip` `AssetLease<AudioClip>` của BGM | `MusicPlayer.BeginPlayAddressable` | `MusicPlayer` (`ChannelState` active & fading-out) | `MusicPlayer` | Khi bài nhạc dừng hẳn, bị thay thế sau khi crossfade fade-out xong, bị hủy giữa chừng lúc đang load, hoặc `MusicPlayer.Dispose()` |
| `AudioClip` `AssetLease<AudioClip>` của SFX | `SfxPlayer.BeginPlayAddressable` (mỗi lượt phát sở hữu 1 lease độc lập) | `SfxPlayer` (`ActivePlayback`) | `SfxPlayer.CompleteAndRecycleAt` | Chỉ sau khi lượt phát đó tự phát xong hoặc bị gọi `Stop()` / `StopAll()` / `Dispose()`. Với nhiều lượt phát cùng clip, Addressables chỉ unload khi lượt phát cuối cùng release lease |
| Pooled `AudioSource` (`PooledAudioSource`) | `AudioService` tạo pool | `SfxPlayer` khi đang phát; `_sfxSourcePool` khi idle | `SfxPlayer` trả về pool khi phát xong/dừng; `AudioService.Dispose()` hủy pool & root | Sau khi `Stop()` + `clip = null` + release `ClipLease` |

---

## 5. Quyết định thiết kế đáng giữ và lý do

1. **Không làm cache/refcount thứ hai trong `AddressablesAssetLoader`**:
   - Unity Addressables (`ResourceManager`) đã có sẵn cơ chế reference counting theo từng `AsyncOperationHandle`.
   - Mỗi lời gọi tạo 1 handle độc lập (`Addressables.LoadAssetAsync<T>(key)`) — tuyệt đối **không** gọi `AssetReference.LoadAssetAsync()` trực tiếp vì `AssetReference` chỉ giữ 1 handle nội bộ duy nhất và sẽ lỗi khi nhiều caller load cùng lúc.
2. **Tách `Task` và `UniTask` bằng cờ `ZEFF_UNITASK` + assembly riêng `ZeffStudio.Framework.UniTask.asmdef`**:
   - Core assemblies chỉ dùng `System.Threading.Tasks.Task` và expose primitive callback không cấp phát `Task` (`PendingAddressablesOperation<T>`, `BeginEnsurePrefabLoaded`, `BeginPlayAddressable`, `PendingSceneOperation<T>`, `BeginAcquireViewInstance`).
   - `ZeffStudio.Framework.UniTask.asmdef` dùng `versionDefines` (`com.cysharp.unitask` -> `ZEFF_UNITASK`) + `defineConstraints: ["ZEFF_UNITASK", "!ZEFF_DISABLE_UNITASK"]` và bọc `#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` trong từng file.
3. **Thứ tự Rent/Return của Pooling**:
   - Lúc `Rent`: áp dụng parent + position/rotation + `SetActive(true)` **trước** khi gọi `IPoolable.OnRentFromPool()`.
   - Lúc `Return`: gọi `IPoolable.OnReturnToPool()` khi GameObject vẫn active, sau đó mới `SetActive(false)` và đưa về container.
4. **Chống lỗi phổ biến của Audio trong Unity**:
   - Chống double-attenuation với `AudioMixer`, chống thu hồi nhầm `AudioSource` khi pause, dùng generational `AudioPlaybackHandle`.
5. **Giữ `Save` tách rời `Audio` và an toàn khi hỏng file**:
   - `SaveService` chỉ phụ thuộc `Common` và dùng `SaveEnvelope` bọc phiên bản + `payloadJson`. `AudioSettingsSaveAdapter` đặt tại `Bootstrap` để giữ kiến trúc DAG sạch.
   - Khi file chính lỗi parse/hỏng byte, `SaveService` thử `.bak`, nhưng **không** tự ép schema cũ vào model mới nếu thiếu migration.
6. **Chuẩn hóa cache key cho UI Pooled Views**:
   - `UIManager` dùng `AddressablesAssetLoader.DescribeKey(key)` (thay vì `key.ToString()`) để hai `AssetReference` khác nhau không bao giờ đụng chung khóa cache theo tên kiểu.
   - `UIManager` chỉ phụ thuộc core `UnityEngine` (`CanvasGroup`, `Transform`, `GameObject`), không ép tham chiếu `UnityEngine.UI` asmdef.
7. **Không Singleton runtime, vẫn debug được trong Editor**:
   - `FrameworkServices` được truyền/inject tường minh. `FrameworkDebugRegistry` chỉ đăng ký dưới `#if UNITY_EDITOR`.

---

## 6. Cách kiểm tra trong Editor, kết quả thực tế và phần chưa kiểm tra

### 6.1. Đã kiểm tra trong môi trường hiện tại (Linux VM không có Unity Editor)
- **Kiểm tra JSON (`json.load`)**: 14/14 file (`package.json` và 13 file `.asmdef`) hợp lệ 100%.
- **Kiểm tra `.meta` UPM**: `95` file `.meta` hợp lệ với `95` GUID 32-hex duy nhất (`0` thiếu, `0` thừa, `0` sai định dạng, `0` trùng).
- **Biên dịch C# 9.0 nghiêm ngặt (`TreatWarningsAsErrors=true`, `.NET SDK 8`) + chạy bộ unit test (dùng Unity/Addressables/UniTask stubs)** trên cả 3 cấu hình cờ:
  1. **Mode A (`Task only`, không `ZEFF_UNITASK`, không `UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error — **25/25 test PASS**.
  2. **Mode B (`ZEFF_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error (gồm toàn bộ `Runtime/`, `Runtime/UniTask/`, `Editor/`, `Samples~/`, `Tests/`) — **27/27 test PASS** (bao gồm `UniTaskIntegrationTests` và `UniTaskBatch1Tests`).
  3. **Mode C (`ZEFF_UNITASK;ZEFF_DISABLE_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error, xác nhận `AsyncBackendInfo.IsUniTaskEnabled == false` — **25/25 test PASS**.
- Các luồng đã được unit test xác nhận tự động:
  - Messaging: priority order, `LeaseBag` auto-unsubscribe, re-entrant subscribe/unsubscribe trong lúc dispatch, cách ly ngoại lệ và `Dispose()`.
  - Save: ghi nguyên tử file thật (`.tmp -> replace`), xoay vòng `.bak`, chặn path traversal, khôi phục tự động từ `.bak` khi file chính hỏng, chuỗi nâng cấp schema `v1 -> v2 -> v3`, chặn thiếu migration (không ghi đè dữ liệu cũ), và `AudioSettingsSaveAdapter` roundtrip + auto-save.
  - Addressables: Load/Release, double-release idempotent, load failure release handle, hủy giữa chừng (cancel/scene-leave) giải phóng handle ngay khi op xong, nhiều caller dùng chung 1 asset giữ lease độc lập, Instantiate & `Dispose()` dọn cả active lẫn in-flight.
  - Pooling: Rent/Return, reset `IPoolable`, chặn double-return (cả `LogWarningAndIgnore` lẫn `ThrowException`), `AddressablesPrefabPool` gộp concurrent load thành 1 lần tải, `Dispose()` hủy toàn bộ active + idle **trước** khi release `AssetLease<GameObject>`, và `Dispose()` khi prefab đang load vẫn release handle an toàn.
  - Audio: Công thức linear->dB & fallback volume khi không có mixer, `MusicPlayer` giữ clip cũ trong suốt crossfade cho tới khi fade-out xong và hủy track cũ nếu đổi track giữa chừng, `SfxPlayer` không trả source khi đang phát / đang pause / `AudioListener.pause`, chỉ trả source + release clip lease khi phát xong hoặc dừng, nhiều SFX trùng clip giữ clip tới khi lượt phát cuối kết thúc.
  - SceneFlow: dọn `PoolRegistry.DisposePoolsForScene` & bắn `BeforeSceneUnload` **trước** khi chuyển/unload scene, báo tiến độ (`IProgress<float>` / `ISceneTransition`), hủy giữa chừng scene additive tự unload scene về muộn.
  - UI: stack focus/blur trên `Screen`/`Popup`, `TryHandleBack`, tái sử dụng view `Pooled` không instantiate lại, khóa input trong lúc `OnShowAsync` đang chờ, prefab thiếu `IUIView` tự release `InstanceLease`, `Dispose()` release toàn bộ active & pooled leases.
  - Common & Bootstrap: `LeaseBag` LIFO & auto-dispose khi thêm sau khi đã dispose, `SceneCancellationScope`, `FrameworkServices.Dispose()` dọn đúng thứ tự phụ thuộc ngược `UI -> SceneFlow -> Audio -> Pools -> Addressables -> Events`.

- **Đã kiểm tra biên dịch thực tế trên Unity Editor trước Đợt 1 (phản hồi người dùng)**:
  - Toàn bộ `Runtime/`, `Editor/`, `Samples~/` trước Đợt 1 biên dịch sạch (0 lỗi); đã sửa 12 vị trí `CS1729` trong `Tests/Runtime/` sang `TestAssetFactory.CreateAudioClip(...)`.
  - Đã tạo đủ `.meta` (`fileFormatVersion: 2`, GUID 32-hex duy nhất) cho toàn bộ file/thư mục ngoài dotfile và `Samples~/` (cập nhật lên 95 file sau Đợt 1).
  - Đã nâng cấp `FrameworkWelcomeWindow` sang **UI Toolkit (`UnityEngine.UIElements`)** hỗ trợ cả Dark/Light skin.

### 6.2. Cách kiểm tra thực tế trong Unity Editor (phần CHƯA kiểm tra vì môi trường không có Unity Editor)
1. Cài/cập nhật package `com.zeffstudio.framework` (`v0.2.0`) trong Unity 2022.3 LTS hoặc Unity 6 qua **Package Manager**.
2. Cài `com.unity.addressables` (1.21+ hoặc 2.x) và mở **Window -> General -> Test Runner -> PlayMode**, chạy toàn bộ tests trong `ZeffStudio.Framework.Tests`.
3. Import sample **Basic Usage** từ Package Manager và làm theo `Samples~/BasicUsage/README.md`:
   - Mở **Window -> Zeff Studio -> Framework Debugger** trong Play Mode và xác nhận:
     - Chuyển scene khi đang load Addressables -> không rò rỉ handle (đối chiếu thêm với **Addressables Event Viewer**).
     - Pool `AddressablesPrefabPool` đổi scene -> active & idle instances bị hủy trước khi refcount prefab về 0 trong Event Viewer.
     - Phát BGM crossfade + nhiều SFX trùng clip Addressables -> `AudioMixer` đổi âm lượng đúng, `AudioSource` chỉ trả về pool sau khi clip phát hết, refcount `AudioClip` về 0 sau khi lượt phát cuối kết thúc.
   - Kiểm tra thêm `SaveService` (`AtomicFileSaveStorage` trên Windows/macOS/Android), `SceneFlowService` với scene Addressables thật, và `UIManager` với prefab `UIViewBase` + `CanvasGroup` thật.
4. Cài `com.cysharp.unitask` (UPM) -> xác nhận `ZeffStudio.Framework.UniTask` và `ZeffStudio.Framework.UniTask.Tests` tự kích hoạt nhờ `versionDefines`, chạy lại Test Runner để xác nhận UniTask thật (gồm `UniTaskBatch1Tests`).
5. Thử `Tools -> Zeff Studio -> Async Flag -> Toggle ZEFF_DISABLE_UNITASK` -> xác nhận project biên dịch sạch ở chế độ chỉ dùng `Task` dù UniTask vẫn đang cài.

---

## 7. Việc còn lại, bước tiếp theo và file nên đọc đầu tiên

### Việc còn lại / mở rộng gợi ý
- [ ] Xác nhận thực tế trong Unity Editor 2022.3 LTS và Unity 6 (Addressables Event Viewer, AudioMixer routing, PlayMode Test Runner, real UniTask UPM integration, file save trên OS thật, SceneFlow Addressables & UI `CanvasGroup`).
- [ ] **Đợt 2 (tùy chọn)**: Time/Pause Lease + `TimerService`, Async State Machine (HFSM), nâng cấp `AudioCue` (voice limit/cooldown), `Addressables` (label/download progress), `Pooling` (prewarm rải frame / VFX auto-return).
- [ ] **Đợt 3 (tùy chọn)**: Nâng cấp `FrameworkDebuggerWindow` sang UI Toolkit + Project Validator Window + thêm tab hướng dẫn Batch 1 vào `FrameworkWelcomeWindow`.

### File agent nên đọc đầu tiên ở phiên làm việc sau
1. `docs/FRAMEWORK_HANDOFF.md` (file này)
2. `AGENTS.md`
3. `Runtime/Bootstrap/FrameworkServices.cs` (điểm nối toàn bộ module và thứ tự khởi tạo/dọn dẹp)
4. Module cụ thể cần chỉnh sửa (`Runtime/Messaging/`, `Runtime/Save/`, `Runtime/Addressables/`, `Runtime/Pooling/`, `Runtime/Audio/`, `Runtime/SceneFlow/`, `Runtime/UI/`, `Runtime/UniTask/`)

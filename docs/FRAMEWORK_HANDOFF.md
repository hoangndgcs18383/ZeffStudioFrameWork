# Zeff Studio Framework — Handoff

## 1. Mục đích và phạm vi framework

`com.zeffstudio.framework` là Unity UPM package cung cấp các hệ thống runtime nền tảng dùng chung cho project Unity (**Unity 2022.3 LTS+ / Unity 6**, **C# 9.0**, **Addressables 1.21+ / 2.x**):

- **Common**: Tiện ích tối thiểu dùng chung nhiều module (`FrameworkLogger`, `LeaseBag`, `SceneCancellationScope`, `AsyncBackendInfo`). Không có lớp gom chung kiểu `GameUtils` / `GlobalManager` / `Helper`.
- **Messaging**: Typed `EventBus` theo instance (không `static event`), hỗ trợ `struct` event ít GC, priority giảm dần, an toàn re-entrancy và trả về `EventSubscription` (`IDisposable`) dùng trực tiếp với `LeaseBag`.
- **Save**: `SaveService` lưu JSON có phiên bản (`SaveEnvelope`), ghi nguyên tử (`.tmp -> replace`) kèm bản dự phòng `.bak` (`AtomicFileSaveStorage`), tự khôi phục từ `.bak` khi file chính hỏng, hỗ trợ `ISaveMigration` nối chuỗi nâng cấp schema, chống path traversal và có `AudioSettingsSaveAdapter` (đặt ở `Bootstrap`) nối với `AudioVolumeController`.
- **Time (`ZeffStudio.Framework.Timing`)**: `TimeService` gồm `TimeScaleController` (pause lease đếm tham chiếu + priority timeScale override) và `TimerService` (scaled/unscaled, lặp, pause/cancel, an toàn khi sửa trong callback). Namespace là `Timing` để không che khuất `UnityEngine.Time`.
- **StateMachine**: `AsyncStateMachine<TContext>` + `IAsyncState<TContext>` / `AsyncStateBase<TContext>` hỗ trợ `EnterAsync` / `Tick` / `ExitAsync`, `ActiveStateToken` gắn vòng đời state và chính sách `RejectIfTransitioning` / `CancelAndReplace`.
- **Addressables**: Quản lý load/instantiate với quyền sở hữu tường minh (`AssetLease<T>`, `InstanceLease`, `AssetGroupLease<T>`), tải theo label (`LoadAssetsByLabelAsync`), kiểm tra dung lượng & tải dependency (`GetDownloadSizeAsync` / `DownloadDependenciesAsync` có progress & retry), xử lý an toàn load lỗi, hủy giữa chừng / rời scene và nhiều caller dùng chung một asset.
- **Pooling**: `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry`, `PoolConfig` (`ScriptableObject`), **prewarm rải frame** (`PrewarmSpreadAsync`) và **`PooledVfxAutoReturn`** tự trả pool theo lifetime / `ParticleSystem`.
- **Audio**: Tách riêng `MusicPlayer` (BGM + crossfade + **ducking lease** mượt) và `SfxPlayer` (pooled `AudioSource`, **giới hạn giọng đồng thời `maxConcurrentVoices`** & **cooldown `cooldownSeconds`** trên `AudioCue`), tích hợp `AudioMixer` / `AudioConfig`.
- **SceneFlow**: Điều phối chuyển scene cho cả `SceneManager` lẫn `Addressables.LoadSceneAsync` (`SceneLease`), báo tiến độ (`IProgress<float>` / `ISceneTransition`), đảm bảo `PoolRegistry.DisposePoolsForScene` chạy **trước** khi unload scene và tự unload scene cộng thêm nếu bị hủy giữa chừng lúc đang load.
- **UI**: `UIManager` & `UIViewBase` quản lý view theo tầng (`Hud`, `Screen`, `Popup`, `Overlay`, `Loading`), giữ `InstanceLease` của cả view đang mở lẫn view `Pooled`, xử lý vòng đời `OnViewCreated` / `OnShowAsync` / `OnFocus` / `OnBlur` / `OnHideAsync`, khóa input khi đang chạy transition và xử lý nút Back (`Overlay -> Popup -> Screen`).
- **Bootstrap**: Composition root tường minh (`FrameworkServices`, `FrameworkBootstrap`), không dùng Singleton global.
- **UniTask Integration**: Hỗ trợ song song cả **C# `Task`** và **`UniTask`**, tách biệt bằng cờ biên dịch `ZEFF_UNITASK` (và cờ tắt chủ động `ZEFF_DISABLE_UNITASK`).
- **Editor Tools**: Bộ 3 cửa sổ **UI Toolkit** đồng bộ Dark/Light skin: cửa sổ hướng dẫn **`Window -> Zeff Studio -> Getting Started Guide`** tích hợp **10 style bố cục chuyển đổi trực tiếp** (`WelcomeStyleCatalog`, nút `◄ / Style / ►` + bảng chọn 2×5 lưu `EditorPrefs`, tự mở 1 lần/phiên & nút `Không hiện lại nữa`), cửa sổ debug Play Mode `Window -> Zeff Studio -> Framework Debugger` (KPI, tìm kiếm, thanh dung lượng pool, tab Systems, nút dừng/dọn nhanh), và `Window -> Zeff Studio -> Framework Validator` (quét `AudioConfig`, `AudioCue`, `PoolConfig`, `FrameworkBootstrap` & async flag). Kèm `AudioCueEditor` và menu `Tools -> Zeff Studio -> Async Flag`.

### Kết quả khảo sát repo ban đầu
- Repo `hoangndgcs18383/ZeffStudioFrameWork` ban đầu hoàn toàn trống (chưa có commit, chưa có `ProjectSettings/ProjectVersion.txt`, `Packages/manifest.json`, `.asmdef`, script cũ hay `AGENTS.md`).
- Không có caller/hệ thống cũ cần giữ tương thích ngược. Framework được xây theo chuẩn UPM package ở root để có thể cài vào nhiều Unity project qua Git URL hoặc local path.

---

## 2. Bảng các module

| Module | Trạng thái | Entry point | File chính | Điểm khởi tạo | Nơi dọn dẹp |
| --- | --- | --- | --- | --- | --- |
| **Common** | Hoàn tất (đã test bằng `dotnet`) | `FrameworkLogger`, `LeaseBag`, `SceneCancellationScope`, `AsyncBackendInfo` | `Runtime/Common/Diagnostics/FrameworkLogger.cs`<br>`Runtime/Common/Lifecycle/LeaseBag.cs`<br>`Runtime/Common/Lifecycle/SceneCancellationScope.cs`<br>`Runtime/Common/Async/AsyncBackendInfo.cs` | `FrameworkServices` tạo `FrameworkLogger`; caller tự tạo `LeaseBag` / `SceneCancellationScope` | Caller gọi `Dispose()` (thường trong `OnDestroy`) |
| **Messaging** | Hoàn tất (đã test bằng `dotnet`) | `EventBus`, `EventSubscription` | `Runtime/Messaging/EventBus.cs` | `FrameworkServices` khởi tạo **thứ 1** | `FrameworkServices.Dispose()` dọn **thứ 7**; caller dispose từng `EventSubscription` / `LeaseBag` |
| **Save** | Hoàn tất (đã test bằng `dotnet`) | `SaveService`, `AtomicFileSaveStorage`, `UnityJsonSaveSerializer`, `ISaveMigration`, `SaveEnvelope`, `SaveLoadResult<T>` | `Runtime/Save/SaveContracts.cs`<br>`Runtime/Save/AtomicFileSaveStorage.cs`<br>`Runtime/Save/UnityJsonSaveSerializer.cs`<br>`Runtime/Save/SaveService.cs` | `FrameworkServices` khởi tạo **thứ 2** | Stateless ngoài `_ioLock`; caller dispose handle `AttachAutoSave` (trong `Bootstrap`) |
| **Time (`Timing`)** | Hoàn tất (đã test bằng `dotnet`) | `TimeService`, `TimeScaleController`, `TimerService`, `PauseLease`, `TimeScaleOverrideLease`, `TimerHandle` | `Runtime/Time/TimeService.cs` | `FrameworkServices` khởi tạo **thứ 3** | `FrameworkServices.Dispose()` dọn **thứ 6** (hủy timer, reset `timeScale = 1`) |
| **StateMachine** | Hoàn tất (đã test bằng `dotnet`) | `AsyncStateMachine<TContext>`, `IAsyncState<TContext>`, `AsyncStateBase<TContext>`, `StateTransitionPolicy` | `Runtime/StateMachine/AsyncStateMachine.cs` | Caller tạo trực tiếp theo vòng đời game/entity | Caller gọi `Dispose()` |
| **Addressables** | Hoàn tất (đã test bằng `dotnet`) | `AddressablesAssetLoader`, `AssetLease<T>`, `InstanceLease`, `AssetGroupLease<T>`, `IAddressablesExtendedBackend` | `Runtime/Addressables/AddressablesAssetLoader.cs`<br>`Runtime/Addressables/AssetLease.cs`<br>`Runtime/Addressables/AddressablesBackend.cs`<br>`Runtime/Addressables/PendingAddressablesOperation.cs`<br>`Runtime/Addressables/AddressablesLoadTypes.cs` | `FrameworkServices` khởi tạo **thứ 4** | `FrameworkServices.Dispose()` dọn **thứ 5**; caller release từng lease sớm hơn qua `lease.Release()` / `LeaseBag` |
| **Pooling** | Hoàn tất (đã test bằng `dotnet`) | `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry`, `PoolConfig`, `PooledVfxAutoReturn`, `IPoolable` | `Runtime/Pooling/ObjectPool.cs`<br>`Runtime/Pooling/ComponentPool.cs`<br>`Runtime/Pooling/AddressablesPrefabPool.cs`<br>`Runtime/Pooling/PoolRegistry.cs`<br>`Runtime/Pooling/PooledVfxAutoReturn.cs`<br>`Runtime/Pooling/PoolContracts.cs`<br>`Runtime/Pooling/PoolConfig.cs` | `FrameworkServices` khởi tạo `PoolRegistry` **thứ 5** (sau Addressables) | `PoolRegistry.DisposePoolsForScene(scene)` khi scene unload, `pool.Dispose()`, và `FrameworkServices.Dispose()` (thứ tự 4) |
| **Audio** | Hoàn tất (đã test bằng `dotnet`) | `AudioService`, `MusicPlayer` (+ `MusicDuckLease`), `SfxPlayer` (+ voice limit/cooldown), `AudioVolumeController`, `AudioConfig`, `AudioCue`, `PooledAudioSource` | `Runtime/Audio/AudioService.cs`<br>`Runtime/Audio/MusicPlayer.cs`<br>`Runtime/Audio/SfxPlayer.cs`<br>`Runtime/Audio/AudioVolumeController.cs`<br>`Runtime/Audio/AudioSourceAdapter.cs`<br>`Runtime/Audio/AudioConfig.cs`<br>`Runtime/Audio/AudioCue.cs`<br>`Runtime/Audio/AudioPlayTypes.cs` | `FrameworkServices` khởi tạo `AudioService` **thứ 6** (sau Addressables và PoolRegistry) | `FrameworkServices.Dispose()` dọn **thứ 3** trước Pooling và Addressables |
| **SceneFlow** | Hoàn tất (đã test bằng `dotnet`) | `SceneFlowService`, `SceneLease`, `SceneLoadRequest`, `ISceneTransition`, `UnitySceneBackend` | `Runtime/SceneFlow/SceneFlowContracts.cs`<br>`Runtime/SceneFlow/PendingSceneOperation.cs`<br>`Runtime/SceneFlow/SceneLease.cs`<br>`Runtime/SceneFlow/SceneFlowService.cs` | `FrameworkServices` khởi tạo **thứ 7** (sau PoolRegistry) | `FrameworkServices.Dispose()` dọn **thứ 2**; additive scene unload qua `lease.UnloadAsync()` / `Dispose()` |
| **UI** | Hoàn tất (đã test bằng `dotnet`) | `UIManager`, `UIViewBase`, `UIViewHandle`, `IUIView`, `UILayer`, `UIViewLifetime` | `Runtime/UI/UIContracts.cs`<br>`Runtime/UI/UIViewBase.cs`<br>`Runtime/UI/UIManager.cs` | `FrameworkServices` khởi tạo **thứ 8** (sau Addressables) | `FrameworkServices.Dispose()` dọn **đầu tiên** (thứ tự 1) để release toàn bộ `InstanceLease` trước Addressables |
| **Bootstrap** | Hoàn tất (đã test bằng `dotnet`) | `FrameworkServices`, `FrameworkBootstrap`, `AudioSettingsSaveAdapter` | `Runtime/Bootstrap/FrameworkServices.cs`<br>`Runtime/Bootstrap/FrameworkBootstrap.cs`<br>`Runtime/Bootstrap/AudioSettingsSaveAdapter.cs` | `FrameworkBootstrap.Awake()` (hoặc khởi tạo trực tiếp `new FrameworkServices(...)` trong DI container) | `FrameworkBootstrap.OnDestroy()` -> detach auto-save -> `FrameworkServices.Dispose()` |
| **UniTask** | Hoàn tất (đã test bằng `dotnet` cả bật/tắt flag) | `AddressablesUniTaskExtensions`, `PoolUniTaskExtensions`, `AudioUniTaskExtensions`, `SaveUniTaskExtensions`, `SceneFlowUniTaskExtensions`, `UIUniTaskExtensions`, `StateMachineUniTaskExtensions` | `Runtime/UniTask/AddressablesUniTaskExtensions.cs`<br>`Runtime/UniTask/PoolUniTaskExtensions.cs`<br>`Runtime/UniTask/AudioUniTaskExtensions.cs`<br>`Runtime/UniTask/SaveUniTaskExtensions.cs`<br>`Runtime/UniTask/SceneFlowUniTaskExtensions.cs`<br>`Runtime/UniTask/UIUniTaskExtensions.cs`<br>`Runtime/UniTask/StateMachineUniTaskExtensions.cs` | Extension methods tĩnh, chỉ biên dịch khi `ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` | Dùng chung vòng đời với service gốc |
| **Editor** | Hoàn tất (đã kiểm tra biên dịch với `UNITY_EDITOR`, chờ kiểm tra UI trong Unity Editor) | `FrameworkWelcomeWindow` (10 style), `FrameworkDebuggerWindow`, `FrameworkValidatorWindow`, `AudioCueEditor`, `AsyncFlagMenuItems` | `Editor/WelcomeStyleCatalog.cs`<br>`Editor/FrameworkEditorTheme.cs`<br>`Editor/FrameworkWelcomeWindow.cs`<br>`Editor/FrameworkDebuggerWindow.cs`<br>`Editor/FrameworkValidatorWindow.cs`<br>`Editor/AudioCueEditor.cs`<br>`Editor/AsyncFlagMenuItems.cs` | Bộ 3 UI Toolkit đồng bộ Dark/Light skin (`Window -> Zeff Studio -> Getting Started Guide` / `Framework Debugger` / `Framework Validator`); Welcome tự mở 1 lần/phiên và nhớ style đã chọn | Tự dọn khi đóng cửa sổ Editor (tự hủy `_blueprintTex`) |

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

### 3.10. Time (Pause Lease, Override & Timer)
```csharp
using (services.Time.Scale.AcquirePauseLease("PausePopup"))
using (services.Audio.Music.AcquireDuckLease(duckScale: 0.3f, fadeSeconds: 0.2f))
{
    // Time.timeScale = 0 cho tới khi TẤT CẢ PauseLease release;
    // BGM tự giảm xuống 0.3 và tăng lại mượt khi đóng popup.
}

TimerHandle cd = services.Time.Timers.Schedule(2f, OnCooldownDone, useUnscaledTime: false);
```

### 3.11. AsyncStateMachine
```csharp
var fsm = new AsyncStateMachine<GameContext>(ctx);
await fsm.ChangeStateAsync(new GameplayState(), StateTransitionPolicy.CancelAndReplace, ct);
// Hoặc UniTask: await fsm.ChangeStateUniTaskAsync(new GameplayState(), ct: ct);
```

*(Xem ví dụ đầy đủ chạy được trong `Samples~/BasicUsage/FrameworkSampleController.cs` và `Samples~/BasicUsage/PooledProjectileExample.cs`.)*

---

## 4. Bảng quyền sở hữu tài nguyên

| Tài nguyên | Ai tạo / load | Ai giữ tham chiếu | Ai release / dispose | Khi nào thực hiện |
| --- | --- | --- | --- | --- |
| `EventSubscription` | `EventBus.Subscribe<T>` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `Dispose()` hoặc `EventBus.Dispose()` | Khi rời scene / `OnDestroy` |
| Save files (`.json`, `.tmp`, `.bak`) | `AtomicFileSaveStorage.WriteAtomic` | Ổ đĩa (`persistentDataPath/ZeffSave`) | `SaveService.Delete(slot)` | Khi reset/xóa slot save |
| `AudioSettingsSaveAdapter` subscription | `AttachAutoSave(...)` | Caller / `FrameworkBootstrap` | Caller / `FrameworkBootstrap.OnDestroy()` | Trước `FrameworkServices.Dispose()` |
| `PauseLease` / `TimeScaleOverrideLease` | `TimeScaleController` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `Release()`/`Dispose()` hoặc `TimeService.Dispose()` | Khi popup/cutscene kết thúc / `OnDestroy` |
| `MusicDuckLease` | `MusicPlayer.AcquireDuckLease` | Caller | Caller gọi `Release()`/`Dispose()` hoặc `MusicPlayer.Dispose()` | Khi hội thoại/cảnh báo kết thúc |
| `AssetLease<T>` / `AssetGroupLease<T>` | `AddressablesAssetLoader.LoadAssetAsync` / `LoadAssetsByLabelAsync` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `lease.Release()` hoặc `LeaseBag.Dispose()` (fallback: `AddressablesAssetLoader.Dispose()`) | Ngay khi caller không dùng asset nữa / `OnDestroy` / đổi scene |
| `InstanceLease` | `AddressablesAssetLoader.InstantiateAsync` / `InstantiateUniTaskAsync` | Caller | Caller gọi `lease.Release()` (`Addressables.ReleaseInstance`) | Khi hủy object / `OnDestroy` / đổi scene |
| `InstanceLease` của UI views | `UIManager.ShowAsync` / `ShowUniTaskAsync` | `UIManager` (active stack hoặc `_pooledViews`) | `UIManager.CloseAsync` (với `DestroyOnClose`), `ClearCachedViews()`, hoặc `UIManager.Dispose()` | Khi đóng view hoặc shutdown (`UI` dispose **trước** `Addressables`) |
| Handle Addressables đang load giữa chừng / download retry | `AddressablesAssetLoader` | `PendingAddressablesOperation<T>` / `StartDownloadAttempt` | `AddressablesAssetLoader` tự động release trong callback `op.OnCompleted` | Ngay thời điểm thao tác Addressables gốc hoàn tất hoặc retry |
| `SceneLease` & handle load scene | `SceneFlowService.BeginLoadScene` / `LoadSceneAsync` | Caller & `SceneFlowService._activeLeases` | `SceneFlowService` (`UnloadSceneAsync`, trước lần `Single` tiếp theo, hoặc `Dispose()`) | Khi unload additive scene, chuyển single scene, hủy giữa chừng, hoặc shutdown |
| Prefab `AssetLease<GameObject>` trong `AddressablesPrefabPool<T>` | `AddressablesPrefabPool<T>` tải 1 lần qua `AddressablesAssetLoader` | `AddressablesPrefabPool<T>` | `AddressablesPrefabPool<T>.Dispose()` | **Sau khi** đã xử lý và hủy toàn bộ active instances + idle instances + container |
| Pooled instances (`ComponentPool` / `AddressablesPrefabPool`) | Pool tạo khi `Prewarm` / `PrewarmSpreadAsync` hoặc `Rent` | Caller giữ khi đang active; Pool giữ trong `_idleStack` khi idle | Caller gọi `Return(item)` (hoặc `PooledVfxAutoReturn`); Pool gọi `Destroy` khi vượt `MaxSize` hoặc `Dispose()` | `Return` lúc dùng xong; `Dispose` lúc đóng pool / unload scene / shutdown |
| `AudioClip` `AssetLease<AudioClip>` của BGM | `MusicPlayer.BeginPlayAddressable` | `MusicPlayer` (`ChannelState` active & fading-out) | `MusicPlayer` | Khi bài nhạc dừng hẳn, bị thay thế sau khi crossfade fade-out xong, bị hủy giữa chừng lúc đang load, hoặc `MusicPlayer.Dispose()` |
| `AudioClip` `AssetLease<AudioClip>` của SFX | `SfxPlayer.BeginPlayAddressable` (mỗi lượt phát sở hữu 1 lease độc lập) | `SfxPlayer` (`ActivePlayback`) | `SfxPlayer.CompleteAndRecycleAt` | Chỉ sau khi lượt phát đó tự phát xong hoặc bị gọi `Stop()` / `StopAll()` / `Dispose()`. Bị chặn bởi voice limit/cooldown sẽ release ngay (hoặc không bắt đầu load) |
| Pooled `AudioSource` (`PooledAudioSource`) | `AudioService` tạo pool | `SfxPlayer` khi đang phát; `_sfxSourcePool` khi idle | `SfxPlayer` trả về pool khi phát xong/dừng; `AudioService.Dispose()` hủy pool & root | Sau khi `Stop()` + `clip = null` + release `ClipLease` |

---

## 5. Quyết định thiết kế đáng giữ và lý do

1. **Không làm cache/refcount thứ hai trong `AddressablesAssetLoader`**:
   - Unity Addressables (`ResourceManager`) đã có sẵn cơ chế reference counting theo từng `AsyncOperationHandle`.
   - `IAddressablesExtendedBackend` được tách riêng khỏi `IAddressablesBackend` để thêm label/download mà không phá tương thích ngược với test double cũ.
2. **Tách `Task` và `UniTask` bằng cờ `ZEFF_UNITASK` + assembly riêng `ZeffStudio.Framework.UniTask.asmdef`**:
   - Core assemblies chỉ dùng `System.Threading.Tasks.Task` và expose primitive callback không cấp phát `Task` (`PendingAddressablesOperation<T>`, `BeginEnsurePrefabLoaded`, `BeginPlayAddressable`, `PendingSceneOperation<T>`, `BeginAcquireViewInstance`).
   - `ZeffStudio.Framework.UniTask.asmdef` dùng `versionDefines` (`com.cysharp.unitask` -> `ZEFF_UNITASK`) + `defineConstraints: ["ZEFF_UNITASK", "!ZEFF_DISABLE_UNITASK"]` và bọc `#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` trong từng file.
3. **Đặt namespace `ZeffStudio.Framework.Timing` (không phải `.Time`)**:
   - C# ưu tiên tìm child namespace `ZeffStudio.Framework.Time` trước `using UnityEngine;`, nên đặt tên `.Time` sẽ che khuất `UnityEngine.Time` ở mọi file nằm trong `namespace ZeffStudio.Framework.*`. Đã phát hiện khi biên dịch và đổi sang `Timing`.
4. **Thứ tự Rent/Return của Pooling & Prewarm rải frame**:
   - Lúc `Rent`: áp dụng parent + position/rotation + `SetActive(true)` **trước** khi gọi `IPoolable.OnRentFromPool()`.
   - Lúc `Return`: gọi `IPoolable.OnReturnToPool()` khi GameObject vẫn active, sau đó mới `SetActive(false)` và đưa về container.
   - `PrewarmSpreadAsync` tận dụng cơ chế idempotent `ObjectPool.Prewarm(targetIdle)` theo từng bước `instancesPerFrame`.
5. **Chống lỗi phổ biến của Audio trong Unity**:
   - Chống double-attenuation với `AudioMixer`, chống thu hồi nhầm `AudioSource` khi pause, dùng generational `AudioPlaybackHandle`.
   - Kiểm tra `maxConcurrentVoices` & `cooldownSeconds` **trước** khi bắt đầu tải Addressables trong `SfxPlayer.BeginPlayAddressable` (tránh tải thừa khi bị chặn).
6. **Giữ `Save` tách rời `Audio` và an toàn khi hỏng file**:
   - `SaveService` chỉ phụ thuộc `Common` và dùng `SaveEnvelope` bọc phiên bản + `payloadJson`. `AudioSettingsSaveAdapter` đặt tại `Bootstrap` để giữ kiến trúc DAG sạch.
7. **Chuẩn hóa cache key cho UI Pooled Views**:
   - `UIManager` dùng `AddressablesAssetLoader.DescribeKey(key)` (thay vì `key.ToString()`) và chỉ phụ thuộc core `UnityEngine` (`CanvasGroup`, `Transform`, `GameObject`).
8. **Không Singleton runtime, vẫn debug được trong Editor**:
   - `FrameworkServices` được truyền/inject tường minh. `FrameworkDebugRegistry` chỉ đăng ký dưới `#if UNITY_EDITOR`.

---

## 6. Cách kiểm tra trong Editor, kết quả thực tế và phần chưa kiểm tra

### 6.1. Đã kiểm tra trong môi trường hiện tại (Linux VM không có Unity Editor)
- **Kiểm tra JSON (`json.load`)**: 16/16 file (`package.json` và 15 file `.asmdef`) hợp lệ 100%.
- **Kiểm tra `.meta` UPM**: `109` file `.meta` hợp lệ với `109` GUID 32-hex duy nhất (`0` thiếu, `0` thừa, `0` sai định dạng, `0` trùng).
- **Biên dịch C# 9.0 nghiêm ngặt (`TreatWarningsAsErrors=true`, `.NET SDK 8`) + chạy bộ unit test (dùng Unity/Addressables/UniTask stubs)** trên cả 3 cấu hình cờ:
  1. **Mode A (`Task only`, không `ZEFF_UNITASK`, không `UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error — **31/31 test PASS**.
  2. **Mode B (`ZEFF_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error (gồm toàn bộ `Runtime/`, `Runtime/UniTask/`, `Editor/`, `Samples~/`, `Tests/`) — **34/34 test PASS** (bao gồm `UniTaskIntegrationTests`, `UniTaskBatch1Tests`, `UniTaskBatch2Tests`).
  3. **Mode C (`ZEFF_UNITASK;ZEFF_DISABLE_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error, xác nhận `AsyncBackendInfo.IsUniTaskEnabled == false` — **31/31 test PASS**.
- Các luồng đã được unit test xác nhận tự động:
  - Messaging: priority order, `LeaseBag` auto-unsubscribe, re-entrant subscribe/unsubscribe trong lúc dispatch, cách ly ngoại lệ và `Dispose()`.
  - Save: ghi nguyên tử file thật (`.tmp -> replace`), xoay vòng `.bak`, chặn path traversal, khôi phục tự động từ `.bak` khi file chính hỏng, chuỗi nâng cấp schema `v1 -> v2 -> v3`, chặn thiếu migration, và `AudioSettingsSaveAdapter` roundtrip + auto-save.
  - Time (`Timing`): chồng nhiều `PauseLease`, ưu tiên `TimeScaleOverrideLease` (Pause luôn thắng với `0f`), scaled vs unscaled `TimerService`, repeating, thêm/hủy timer an toàn trong callback.
  - StateMachine: `EnterAsync` / `Tick` / `ExitAsync`, `ActiveStateToken` tự hủy khi đổi state, `RejectIfTransitioning` và `CancelAndReplace`.
  - Addressables: Load/Release, double-release idempotent, load failure release handle, hủy giữa chừng, nhiều caller dùng chung 1 asset, Instantiate & `Dispose()`, **`LoadAssetsByLabelAsync` (`AssetGroupLease`)**, **`GetDownloadSizeAsync`**, **`DownloadDependenciesAsync`** có progress & retry.
  - Pooling: Rent/Return, reset `IPoolable`, chặn double-return, `AddressablesPrefabPool` gộp concurrent load, `Dispose()` đúng thứ tự, **`PrewarmSpreadAsync`** chia đúng batch theo frame.
  - Audio: linear->dB & fallback volume, `MusicPlayer` crossfade & hủy load cũ, **`MusicDuckLease`** giảm/hồi mượt, `SfxPlayer` giữ source/clip tới khi phát xong/dừng, **`maxConcurrentVoices` & `cooldownSeconds`**.
  - SceneFlow: dọn `PoolRegistry.DisposePoolsForScene` & bắn `BeforeSceneUnload` **trước** khi chuyển/unload scene, báo tiến độ, hủy giữa chừng scene additive tự unload scene về muộn.
  - UI: stack focus/blur, `TryHandleBack`, tái sử dụng view `Pooled`, khóa input trong lúc `OnShowAsync`, prefab thiếu `IUIView` tự release `InstanceLease`, `Dispose()` release toàn bộ active & pooled leases.
  - Common & Bootstrap: `LeaseBag` LIFO, `SceneCancellationScope`, `FrameworkServices.Dispose()` dọn đúng thứ tự phụ thuộc ngược `UI -> SceneFlow -> Audio -> Pools -> Addressables -> Time -> Events`.

- **Đã kiểm tra biên dịch thực tế trên Unity Editor trước Đợt 1 (phản hồi người dùng)**:
  - Toàn bộ `Runtime/`, `Editor/`, `Samples~/` trước Đợt 1 biên dịch sạch (0 lỗi); đã sửa 12 vị trí `CS1729` trong `Tests/Runtime/` sang `TestAssetFactory.CreateAudioClip(...)`.
  - Đã tạo đủ `.meta` (`fileFormatVersion: 2`, GUID 32-hex duy nhất) cho toàn bộ file/thư mục ngoài dotfile và `Samples~/` (cập nhật lên `109` file sau khi thêm `WelcomeStyleCatalog.cs`).
  - Đã hoàn thiện bộ 3 cửa sổ **UI Toolkit (`UnityEngine.UIElements`)** hỗ trợ Dark/Light skin (`FrameworkWelcomeWindow` 8 chủ đề với **10 style bố cục chuyển đổi trực tiếp** qua `WelcomeStyleCatalog.cs`, `FrameworkDebuggerWindow` live + KPI + filter + Systems tab, `FrameworkValidatorWindow` quét cấu hình).

### 6.2. Cách kiểm tra thực tế trong Unity Editor (phần CHƯA kiểm tra vì môi trường không có Unity Editor)
1. Cài/cập nhật package `com.zeffstudio.framework` (`v0.4.0`) trong Unity 2022.3 LTS hoặc Unity 6 qua **Package Manager**.
2. Cài `com.unity.addressables` (1.21+ hoặc 2.x) và mở **Window -> General -> Test Runner -> PlayMode**, chạy toàn bộ tests trong `ZeffStudio.Framework.Tests`.
3. Kiểm tra giao diện **UI Toolkit** trên cả Dark/Light skin của 3 cửa sổ:
   - `Window -> Zeff Studio -> Getting Started Guide` (chuyển thử **cả 10 style** bằng `◄`, `Style XX/10 ▾` mở bảng chọn 2×5 và `►`, xác nhận `EditorPrefs` nhớ style sau khi đóng/mở lại, kiểm tra texture chấm nền Blueprint, 8 chủ đề, nút copy code và nút `Không hiện lại nữa`).
   - `Window -> Zeff Studio -> Framework Debugger` (Play Mode: KPI strip, search filter, thanh dung lượng pool, tab `Systems`, nút dừng/dọn nhanh).
   - `Window -> Zeff Studio -> Framework Validator` (quét `AudioConfig`, `AudioCue`, `PoolConfig`, `FrameworkBootstrap` và nút `Ping`).
4. Kiểm tra runtime Play Mode với Addressables Event Viewer, `PooledVfxAutoReturn` (`ParticleSystem` thật), remote download/label, `MusicDuckLease`, `AudioCue` voice limit/cooldown, `TimeService` pause leases, `SaveService` trên OS thật, `SceneFlow` Addressables và `UIViewBase` + `CanvasGroup`.
5. Cài `com.cysharp.unitask` (UPM) -> xác nhận `ZeffStudio.Framework.UniTask` và `ZeffStudio.Framework.UniTask.Tests` tự kích hoạt nhờ `versionDefines`, chạy lại Test Runner (gồm `UniTaskBatch1Tests` và `UniTaskBatch2Tests`), và thử `Tools -> Zeff Studio -> Async Flag -> Toggle ZEFF_DISABLE_UNITASK`.

---

## 7. Việc còn lại, bước tiếp theo và file nên đọc đầu tiên

### Việc còn lại / mở rộng gợi ý
- [ ] Xác nhận thực tế toàn bộ runtime module & giao diện 3 cửa sổ UI Toolkit của **v0.4.0** trong Unity Editor 2022.3 LTS và Unity 6.
- [ ] (Tùy chọn theo thể loại game) Input Context Locker (kèm optional `versionDefines` cho Unity Input System), Localization bridge, Config/Data Table Registry, Red Dot notification tree.

### File agent nên đọc đầu tiên ở phiên làm việc sau
1. `docs/FRAMEWORK_HANDOFF.md` (file này)
2. `AGENTS.md`
3. `Runtime/Bootstrap/FrameworkServices.cs` (điểm nối toàn bộ module và thứ tự khởi tạo/dọn dẹp)
4. Module cụ thể cần chỉnh sửa (`Runtime/Messaging/`, `Runtime/Save/`, `Runtime/Time/`, `Runtime/StateMachine/`, `Runtime/Addressables/`, `Runtime/Pooling/`, `Runtime/Audio/`, `Runtime/SceneFlow/`, `Runtime/UI/`, `Runtime/UniTask/`, `Editor/`)

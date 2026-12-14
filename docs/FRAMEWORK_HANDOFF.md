# Zeff Studio Framework — Handoff

## 1. Mục đích và phạm vi framework

`com.zeffstudio.framework` là Unity UPM package cung cấp các hệ thống runtime nền tảng dùng chung cho project Unity (**Unity 2022.3 LTS+ / Unity 6**, **C# 9.0**, **Addressables 1.21+ / 2.x**):

- **Common**: Tiện ích tối thiểu dùng chung nhiều module (`FrameworkLogger`, `LeaseBag`, `SceneCancellationScope`, `AsyncBackendInfo`). Không có lớp gom chung kiểu `GameUtils` / `GlobalManager` / `Helper`.
- **Messaging**: Typed `EventBus` theo instance (không `static event`), hỗ trợ `struct` event ít GC, priority giảm dần, an toàn re-entrancy và trả về `EventSubscription` (`IDisposable`) dùng trực tiếp với `LeaseBag`.
- **Observables**: `BindableProperty<T>` (`IReadOnlyBindable<T>`) & `BindableList<T>` (`IReadOnlyBindableList<T>`) bổ sung trạng thái có snapshot cho UI mà không cần UniRx/R3, deduplicate theo `IEqualityComparer<T>` không boxing, cách ly ngoại lệ & hỗ trợ re-entrant dispose qua `LeaseBag`.
- **Save**: `SaveService` lưu JSON có phiên bản (`SaveEnvelope`), ghi nguyên tử (`.tmp -> replace`) kèm bản dự phòng `.bak` (`AtomicFileSaveStorage`), tự khôi phục từ `.bak` khi file chính hỏng, hỗ trợ `ISaveMigration` nối chuỗi nâng cấp schema, chống path traversal và có `AudioSettingsSaveAdapter` (đặt ở `Bootstrap`) nối với `AudioVolumeController`.
- **Time (`ZeffStudio.Framework.Timing`)**: `TimeService` gồm `TimeScaleController` (pause lease đếm tham chiếu + priority timeScale override) và `TimerService` (scaled/unscaled, lặp, pause/cancel, an toàn khi sửa trong callback). Namespace là `Timing` để không che khuất `UnityEngine.Time`.
- **Tweening (`ZeffStudio.Framework.Tweening`)**: `TweenService` chạy procedural tween không cấp phát GC (float, `Vector3`, `Color`), hỗ trợ `EaseType` (`EaseEvaluator`), `useUnscaledTime` / tôn trọng `TimeService` pause, `await` hoàn tất/hủy (`TweenHandle`), `CompleteAll`/`KillAll`, kèm `CanvasGroupSceneTransition` triển khai `ISceneTransition` dùng cho `SceneFlowService`. Namespace là `Tweening` để không che khuất `UnityEngine.Motion`.
- **Input (`ZeffStudio.Framework.InputRouting`)**: `InputContextService` quản lý ngữ cảnh & khóa kênh input (`InputChannelMask`) theo `InputContextLease` (ưu tiên cao nhất thắng, đồng ưu tiên dùng LIFO) và `InputBlockLease` cộng dồn bitwise OR, đồng bộ qua `IReadOnlyBindable<InputChannelMask>` & `IInputChannelSink`, nối tự động với `UIManager.InputLockChanged` qua `UIInputBridge` (trong `Bootstrap`). Namespace là `InputRouting` để không che khuất `UnityEngine.Input`.
- **StateMachine**: `AsyncStateMachine<TContext>` + `IAsyncState<TContext>` / `AsyncStateBase<TContext>` hỗ trợ `EnterAsync` / `Tick` / `ExitAsync`, `ActiveStateToken` gắn vòng đời state và chính sách `RejectIfTransitioning` / `CancelAndReplace`.
- **Sequencing**: `AsyncSequenceBuilder` / `AsyncSequence` (`.Do`, `.Then`, `.Delay`, `.Parallel`, `.Retry`, `.WithTimeout`, rollback LIFO qua `ICompensatableStep`) và `AsyncCommandQueue` chạy FIFO tôn trọng pause (`TimeService`), cách ly lỗi từng lệnh và hủy sạch khi `Dispose()`.
- **Addressables**: Quản lý load/instantiate với quyền sở hữu tường minh (`AssetLease<T>`, `InstanceLease`, `AssetGroupLease<T>`), tải theo label (`LoadAssetsByLabelAsync`), kiểm tra dung lượng & tải dependency (`GetDownloadSizeAsync` / `DownloadDependenciesAsync` có progress & retry), xử lý an toàn load lỗi, hủy giữa chừng / rời scene và nhiều caller dùng chung một asset.
- **Localization (`ZeffStudio.Framework.Localization`)**: `LocalizationService` tải ngôn ngữ qua Addressables (`ScriptableLocalizationTable` hoặc JSON qua `LoadJsonLocaleAsync`), **hoán đổi lease nguyên tử** (giữ bảng ngôn ngữ cũ cho tới khi bảng mới load thành công), fallback về `FallbackLocale`, format tham số an toàn không ném ngoại lệ UI (`Format`), và `BindKey` / `LocalizedTextBinder` tự cập nhật khi đổi ngôn ngữ.
- **Data (`ZeffStudio.Framework.Data`)**: `DataRegistry` tải và tra cứu bảng dữ liệu tĩnh $O(1)$ (`ScriptableDataTable<TKey, TRow>`, `MemoryDataTable<TKey, TRow>`, `LoadAssetRowsByLabelAsync`, `LoadJsonTableAsync`), giữ `AssetLease`/`AssetGroupLease` đến khi unload và release ngay `TextAsset` sau khi parse JSON.
- **RedDot (`ZeffStudio.Framework.RedDot`)**: `RedDotService` quản lý cây thông báo phân cấp dạng `"Menu/Shop/Daily"` tính tổng đếm lên tổ tiên trong $O(\text{depth})$, hỗ trợ `SetCount`, `SetFlag`, `Increment`, `ClearPath`, `ClearAll`, ràng buộc qua `Bind` / `BindFlag` (chỉ phát khi cờ bật/tắt đổi trạng thái + tích hợp `LeaseBag`) và `CopyActiveNodesDebugInfo`.
- **Pooling**: `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry`, `PoolConfig` (`ScriptableObject`), **prewarm rải frame** (`PrewarmSpreadAsync`) và **`PooledVfxAutoReturn`** tự trả pool theo lifetime / `ParticleSystem`.
- **Audio**: Tách riêng `MusicPlayer` (BGM + crossfade + **ducking lease** mượt) và `SfxPlayer` (pooled `AudioSource`, **giới hạn giọng đồng thời `maxConcurrentVoices`** & **cooldown `cooldownSeconds`** trên `AudioCue`), tích hợp `AudioMixer` / `AudioConfig`.
- **SceneFlow**: Điều phối chuyển scene cho cả `SceneManager` lẫn `Addressables.LoadSceneAsync` (`SceneLease`), báo tiến độ (`IProgress<float>` / `ISceneTransition` / `CanvasGroupSceneTransition`), đảm bảo `PoolRegistry.DisposePoolsForScene` chạy **trước** khi unload scene và tự unload scene cộng thêm nếu bị hủy giữa chừng lúc đang load.
- **UI**: `UIManager` & `UIViewBase` quản lý view theo tầng (`Hud`, `Screen`, `Popup`, `Overlay`, `Loading`), giữ `InstanceLease` của cả view đang mở lẫn view `Pooled`, xử lý `OnViewCreated` / `OnShowAsync` / `OnFocus` / `OnBlur` / `OnHideAsync`, khóa input khi transition và nút Back (`Overlay -> Popup -> Screen`). Đợt 5 bổ sung **Awaitable Modal Dialog** (`ShowDialogAsync<TResult>`, `ConfirmAsync` an toàn khi bấm Back / cancel / `Dispose()`) và **Pooled Toast Queue** (`UIManager.Toasts` tôn trọng `maxVisibleToasts`, `ToastOverflowPolicy`, tick unscaled & không khóa input).
- **Bootstrap**: Composition root tường minh (`FrameworkServices` với 14 service + `Tick`, `FrameworkBootstrap`, `AudioSettingsSaveAdapter`, `UIInputBridge`), không dùng Singleton global.
- **UniTask Integration**: Hỗ trợ song song cả **C# `Task`** và **`UniTask`** cho 11 nhóm API async (`Addressables`, `Pooling`, `Audio`, `Save`, `SceneFlow`, `UI` + Dialog, `StateMachine`, `Data`, `Sequencing`, `Localization`, `Tweening`), tách biệt bằng cờ biên dịch `ZEFF_UNITASK` (và cờ tắt chủ động `ZEFF_DISABLE_UNITASK`).
- **Editor Tools**: Bộ 3 cửa sổ **UI Toolkit** đồng bộ Dark/Light skin: cửa sổ hướng dẫn **`Window -> Zeff Studio -> Getting Started Guide`** (10 chủ đề gồm Đợt 5 ở mục `09`, tích hợp **10 style bố cục chuyển đổi trực tiếp** qua `WelcomeStyleCatalog`, nút `◄ / Style / ►` + bảng chọn 2×5 lưu `EditorPrefs`, tự mở 1 lần/phiên & nút `Không hiện lại nữa`), cửa sổ debug Play Mode `Window -> Zeff Studio -> Framework Debugger` (KPI, tìm kiếm, thanh dung lượng pool, tab Systems gồm **Input / Data Registry / Command Queue / UI Toasts / Localization / Red Dot Tree / Tweening**, nút dừng/dọn/reset nhanh), và `Window -> Zeff Studio -> Framework Validator` (quét `AudioConfig`, `AudioCue`, `PoolConfig`, `DataTableAssetBase`, **`LocalizationTableAssetBase`**, `FrameworkBootstrap` & async flag). Kèm `AudioCueEditor` và menu `Tools -> Zeff Studio -> Async Flag`.

### Kết quả khảo sát repo ban đầu
- Repo `hoangndgcs18383/ZeffStudioFrameWork` ban đầu hoàn toàn trống (chưa có commit, chưa có `ProjectSettings/ProjectVersion.txt`, `Packages/manifest.json`, `.asmdef`, script cũ hay `AGENTS.md`).
- Không có caller/hệ thống cũ cần giữ tương thích ngược. Framework được xây theo chuẩn UPM package ở root để có thể cài vào nhiều Unity project qua Git URL hoặc local path.

---

## 2. Bảng các module

| Module | Trạng thái | Entry point | File chính | Điểm khởi tạo | Nơi dọn dẹp |
| --- | --- | --- | --- | --- | --- |
| **Common** | Hoàn tất (đã test bằng `dotnet`) | `FrameworkLogger`, `LeaseBag`, `SceneCancellationScope`, `AsyncBackendInfo` | `Runtime/Common/Diagnostics/FrameworkLogger.cs`<br>`Runtime/Common/Lifecycle/LeaseBag.cs`<br>`Runtime/Common/Lifecycle/SceneCancellationScope.cs`<br>`Runtime/Common/Async/AsyncBackendInfo.cs` | `FrameworkServices` tạo `FrameworkLogger`; caller tự tạo `LeaseBag` / `SceneCancellationScope` | Caller gọi `Dispose()` (thường trong `OnDestroy`) |
| **Observables** | Hoàn tất (đã test bằng `dotnet`) | `BindableProperty<T>`, `BindableList<T>`, `IReadOnlyBindable<T>`, `BindableSubscription` | `Runtime/Observables/BindableProperty.cs`<br>`Runtime/Observables/BindableList.cs` | Caller / service sở hữu state tạo | Caller dispose `BindableSubscription` (qua `LeaseBag`); chủ sở hữu gọi `Dispose()` |
| **Messaging** | Hoàn tất (đã test bằng `dotnet`) | `EventBus`, `EventSubscription` | `Runtime/Messaging/EventBus.cs` | `FrameworkServices` khởi tạo **thứ 1** | `FrameworkServices.Dispose()` dọn **thứ 13**; caller dispose từng `EventSubscription` / `LeaseBag` |
| **Save** | Hoàn tất (đã test bằng `dotnet`) | `SaveService`, `AtomicFileSaveStorage`, `UnityJsonSaveSerializer`, `ISaveMigration`, `SaveEnvelope`, `SaveLoadResult<T>` | `Runtime/Save/SaveContracts.cs`<br>`Runtime/Save/AtomicFileSaveStorage.cs`<br>`Runtime/Save/UnityJsonSaveSerializer.cs`<br>`Runtime/Save/SaveService.cs` | `FrameworkServices` khởi tạo **thứ 2** | Stateless ngoài `_ioLock`; caller dispose handle `AttachAutoSave` (trong `Bootstrap`) |
| **RedDot** | Hoàn tất (đã test bằng `dotnet`) | `RedDotService`, `RedDotNodeDebugInfo` | `Runtime/RedDot/RedDotService.cs` | `FrameworkServices` khởi tạo **thứ 3** | `FrameworkServices.Dispose()` dọn **thứ 12**; caller dispose từng binding qua `LeaseBag` |
| **Time (`Timing`)** | Hoàn tất (đã test bằng `dotnet`) | `TimeService`, `TimeScaleController`, `TimerService`, `PauseLease`, `TimeScaleOverrideLease`, `TimerHandle` | `Runtime/Time/TimeService.cs` | `FrameworkServices` khởi tạo **thứ 4** | `FrameworkServices.Dispose()` dọn **thứ 11** (hủy timer, reset `timeScale = 1`) |
| **Tweening** | Hoàn tất (đã test bằng `dotnet`) | `TweenService`, `TweenHandle`, `EaseType`, `EaseEvaluator`, `CanvasGroupSceneTransition` | `Runtime/Tweening/EaseEvaluator.cs`<br>`Runtime/Tweening/TweenService.cs`<br>`Runtime/Tweening/CanvasGroupSceneTransition.cs` | `FrameworkServices` khởi tạo **thứ 5** (sau `Time`) | `FrameworkServices.Dispose()` dọn **thứ 10** (`KillAll()` trước `Time`) |
| **Input (`InputRouting`)** | Hoàn tất (đã test bằng `dotnet`) | `InputContextService`, `InputChannelMask`, `InputBlockLease`, `InputContextLease`, `IInputChannelSink` | `Runtime/Input/InputContracts.cs`<br>`Runtime/Input/InputContextService.cs` | `FrameworkServices` khởi tạo **thứ 6** (sau `Observables`) | `FrameworkServices.Dispose()` dọn **thứ 9**; caller release từng lease sớm hơn qua `Release()` / `LeaseBag` |
| **StateMachine** | Hoàn tất (đã test bằng `dotnet`) | `AsyncStateMachine<TContext>`, `IAsyncState<TContext>`, `AsyncStateBase<TContext>`, `StateTransitionPolicy` | `Runtime/StateMachine/AsyncStateMachine.cs` | Caller tạo trực tiếp theo vòng đời game/entity | Caller gọi `Dispose()` |
| **Sequencing** | Hoàn tất (đã test bằng `dotnet`) | `AsyncSequenceBuilder`, `AsyncSequence`, `AsyncCommandQueue`, `IAsyncStep`, `ICompensatableStep` | `Runtime/Sequencing/SequenceContracts.cs`<br>`Runtime/Sequencing/AsyncSequenceBuilder.cs`<br>`Runtime/Sequencing/AsyncCommandQueue.cs` | `FrameworkServices` tạo `Sequences` **thứ 7** (sau `Time`) + `CreateSequence()` | `FrameworkServices.Dispose()` dọn **thứ 8** (`CancelAll()` trước `Time`) |
| **Addressables** | Hoàn tất (đã test bằng `dotnet`) | `AddressablesAssetLoader`, `AssetLease<T>`, `InstanceLease`, `AssetGroupLease<T>`, `IAddressablesExtendedBackend` | `Runtime/Addressables/AddressablesAssetLoader.cs`<br>`Runtime/Addressables/AssetLease.cs`<br>`Runtime/Addressables/AddressablesBackend.cs`<br>`Runtime/Addressables/PendingAddressablesOperation.cs`<br>`Runtime/Addressables/AddressablesLoadTypes.cs` | `FrameworkServices` khởi tạo **thứ 8** | `FrameworkServices.Dispose()` dọn **thứ 7**; caller release từng lease sớm hơn qua `lease.Release()` / `LeaseBag` |
| **Localization** | Hoàn tất (đã test bằng `dotnet`) | `LocalizationService`, `ScriptableLocalizationTable`, `MemoryLocalizationTable`, `JsonLocalizationTableParser`, `LocalizedTextBinder` | `Runtime/Localization/LocalizationContracts.cs`<br>`Runtime/Localization/ScriptableLocalizationTable.cs`<br>`Runtime/Localization/LocalizationService.cs`<br>`Runtime/Localization/LocalizedTextBinder.cs` | `FrameworkServices` khởi tạo **thứ 9** (sau `Addressables`) | `FrameworkServices.Dispose()` dọn **thứ 6** (trước `Addressables`); hoán đổi lease cũ tự động khi đổi locale |
| **Data** | Hoàn tất (đã test bằng `dotnet`) | `DataRegistry`, `ScriptableDataTable<TKey, TRow>`, `MemoryDataTable<TKey, TRow>`, `DataTableAssetBase`, `IDataRow<TKey>` | `Runtime/Data/DataContracts.cs`<br>`Runtime/Data/ScriptableDataTable.cs`<br>`Runtime/Data/DataRegistry.cs` | `FrameworkServices` khởi tạo **thứ 10** (sau `Addressables`) | `FrameworkServices.Dispose()` dọn **thứ 5** (trước `Addressables`); hoặc `UnloadTable` / `UnloadAll` |
| **Pooling** | Hoàn tất (đã test bằng `dotnet`) | `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, `PoolRegistry`, `PoolConfig`, `PooledVfxAutoReturn`, `IPoolable` | `Runtime/Pooling/ObjectPool.cs`<br>`Runtime/Pooling/ComponentPool.cs`<br>`Runtime/Pooling/AddressablesPrefabPool.cs`<br>`Runtime/Pooling/PoolRegistry.cs`<br>`Runtime/Pooling/PooledVfxAutoReturn.cs`<br>`Runtime/Pooling/PoolContracts.cs`<br>`Runtime/Pooling/PoolConfig.cs` | `FrameworkServices` khởi tạo `PoolRegistry` **thứ 11** (sau `Addressables`) | `PoolRegistry.DisposePoolsForScene(scene)` khi scene unload, `pool.Dispose()`, và `FrameworkServices.Dispose()` (thứ tự 4) |
| **Audio** | Hoàn tất (đã test bằng `dotnet`) | `AudioService`, `MusicPlayer` (+ `MusicDuckLease`), `SfxPlayer` (+ voice limit/cooldown), `AudioVolumeController`, `AudioConfig`, `AudioCue`, `PooledAudioSource` | `Runtime/Audio/AudioService.cs`<br>`Runtime/Audio/MusicPlayer.cs`<br>`Runtime/Audio/SfxPlayer.cs`<br>`Runtime/Audio/AudioVolumeController.cs`<br>`Runtime/Audio/AudioSourceAdapter.cs`<br>`Runtime/Audio/AudioConfig.cs`<br>`Runtime/Audio/AudioCue.cs`<br>`Runtime/Audio/AudioPlayTypes.cs` | `FrameworkServices` khởi tạo `AudioService` **thứ 12** (sau `Addressables` và `PoolRegistry`) | `FrameworkServices.Dispose()` dọn **thứ 3** trước `Pooling`, `Data`, `Localization` và `Addressables` |
| **SceneFlow** | Hoàn tất (đã test bằng `dotnet`) | `SceneFlowService`, `SceneLease`, `SceneLoadRequest`, `ISceneTransition`, `UnitySceneBackend` | `Runtime/SceneFlow/SceneFlowContracts.cs`<br>`Runtime/SceneFlow/PendingSceneOperation.cs`<br>`Runtime/SceneFlow/SceneLease.cs`<br>`Runtime/SceneFlow/SceneFlowService.cs` | `FrameworkServices` khởi tạo **thứ 13** (sau `PoolRegistry`) | `FrameworkServices.Dispose()` dọn **thứ 2**; additive scene unload qua `lease.UnloadAsync()` / `Dispose()` |
| **UI** | Hoàn tất (đã test bằng `dotnet`) | `UIManager` (+ `Toasts`, `ShowDialogAsync`, `ConfirmAsync`), `UIViewBase`, `UIDialogViewBase<T>`, `UIToastViewBase`, `UIViewHandle` | `Runtime/UI/UIContracts.cs`<br>`Runtime/UI/UIDialogContracts.cs`<br>`Runtime/UI/UIToastQueue.cs`<br>`Runtime/UI/UIViewBase.cs`<br>`Runtime/UI/UIManager.cs` | `FrameworkServices` khởi tạo **thứ 14** (sau `Addressables`) | `FrameworkServices.Dispose()` dọn **đầu tiên** (thứ tự 1) để release toàn bộ active/pooled view + toast `InstanceLease` trước `Addressables` |
| **Bootstrap** | Hoàn tất (đã test bằng `dotnet`) | `FrameworkServices`, `FrameworkBootstrap`, `AudioSettingsSaveAdapter`, `UIInputBridge` | `Runtime/Bootstrap/FrameworkServices.cs`<br>`Runtime/Bootstrap/FrameworkBootstrap.cs`<br>`Runtime/Bootstrap/AudioSettingsSaveAdapter.cs`<br>`Runtime/Bootstrap/UIInputBridge.cs` | `FrameworkBootstrap.Awake()` (hoặc khởi tạo trực tiếp `new FrameworkServices(...)` trong DI container) | `FrameworkBootstrap.OnDestroy()` -> detach `UIInputBridge` & auto-save -> `FrameworkServices.Dispose()` |
| **UniTask** | Hoàn tất (đã test bằng `dotnet` cả bật/tắt flag) | `AddressablesUniTaskExtensions`, `PoolUniTaskExtensions`, `AudioUniTaskExtensions`, `SaveUniTaskExtensions`, `SceneFlowUniTaskExtensions`, `UIUniTaskExtensions`, `StateMachineUniTaskExtensions`, `DataUniTaskExtensions`, `SequencingUniTaskExtensions`, `LocalizationUniTaskExtensions`, `TweeningUniTaskExtensions` | `Runtime/UniTask/AddressablesUniTaskExtensions.cs`<br>`Runtime/UniTask/PoolUniTaskExtensions.cs`<br>`Runtime/UniTask/AudioUniTaskExtensions.cs`<br>`Runtime/UniTask/SaveUniTaskExtensions.cs`<br>`Runtime/UniTask/SceneFlowUniTaskExtensions.cs`<br>`Runtime/UniTask/UIUniTaskExtensions.cs`<br>`Runtime/UniTask/StateMachineUniTaskExtensions.cs`<br>`Runtime/UniTask/DataUniTaskExtensions.cs`<br>`Runtime/UniTask/SequencingUniTaskExtensions.cs`<br>`Runtime/UniTask/LocalizationUniTaskExtensions.cs`<br>`Runtime/UniTask/TweeningUniTaskExtensions.cs` | Extension methods tĩnh, chỉ biên dịch khi `ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` | Dùng chung vòng đời với service gốc |
| **Editor** | Hoàn tất (đã kiểm tra biên dịch với `UNITY_EDITOR`, chờ kiểm tra UI trong Unity Editor) | `FrameworkWelcomeWindow` (10 chủ đề, 10 style), `FrameworkDebuggerWindow`, `FrameworkValidatorWindow`, `AudioCueEditor`, `AsyncFlagMenuItems` | `Editor/WelcomeStyleCatalog.cs`<br>`Editor/FrameworkEditorTheme.cs`<br>`Editor/FrameworkWelcomeWindow.cs`<br>`Editor/FrameworkDebuggerWindow.cs`<br>`Editor/FrameworkValidatorWindow.cs`<br>`Editor/AudioCueEditor.cs`<br>`Editor/AsyncFlagMenuItems.cs` | Bộ 3 UI Toolkit đồng bộ Dark/Light skin (`Window -> Zeff Studio -> Getting Started Guide` / `Framework Debugger` / `Framework Validator`); Welcome tự mở 1 lần/phiên và nhớ style đã chọn | Tự dọn khi đóng cửa sổ Editor (tự hủy `_blueprintTex`) |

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

### 3.12. Observables (`BindableProperty` & `BindableList`)
```csharp
var hp = new BindableProperty<int>(100);
_leases.Add(hp.Bind(val => hpText.text = val.ToString(), invokeImmediately: true));
_leases.Add(hp.BindTransition((prev, next) => Debug.Log($"HP: {prev} -> {next}")));
hp.Value = 80; // Tự động deduplicate nếu ghi trùng giá trị.

var items = new BindableList<string>();
_leases.Add(items.Bind(change => Debug.Log($"{change.Kind} @ {change.Index}")));
items.Add("Potion");
```

### 3.13. Input Routing Leases & `UIInputBridge`
```csharp
// Khóa hoặc ưu tiên ngữ cảnh theo Lease (không lo kẹt khóa khi nhiều hệ thống chồng lên nhau):
using (services.Input.PushContext(InputChannelMask.UI | InputChannelMask.Tutorial, priority: 10, "Dialog"))
using (services.Input.AcquireBlock(InputChannelMask.UI, "ModalFade"))
{
    // CurrentChannels = Tutorial (UI bị block chồng lên context Dialog).
}

// FrameworkBootstrap tự nối UIInputBridge khi bật blockUiInputDuringTransitions:
_leases.Add(UIInputBridge.AttachTransitionBlocker(services.UI, services.Input));
```

### 3.14. Data Table Registry (ScriptableObject, Label & JSON)
```csharp
var itemTable = await services.Data.LoadScriptableTableAsync<ItemTable, string, ItemRow>("data/items", ct);
ItemRow potion = itemTable.GetRequired("potion"); // Tra cứu O(1), lease giữ tại DataRegistry.

// Load theo Label giữ AssetGroupLease; LoadJsonTableAsync tự Release TextAsset ngay sau khi parse:
await services.Data.LoadJsonTableAsync<int, EnemyRow>("data/enemies", cancellationToken: ct);
services.Data.UnloadTable<string, ItemRow>();
```

### 3.15. Async Sequencing & Command Queue
```csharp
SequenceExecutionResult result = await services.CreateSequence()
    .Do("Prepare", () => OpenCurtain())
    .Delay(0.5f, useUnscaledTime: false) // Tôn trọng TimeService PauseLease
    .Retry("FetchConfig", token => FetchAsync(token), maxRetries: 2)
    .WithTimeout("LoadAssets", token => PreloadAsync(token), timeoutSeconds: 5f)
    .TryExecuteAsync(SequenceFailurePolicy.Abort, compensateOnFailure: true, ct: ct);

// FIFO queue:
int score = await services.Sequences.EnqueueAsync("ResolveTurn", async token => await ScoreTurnAsync(token), ct);
```

### 3.16. Localization (Addressables Atomic Lease Swap + Fallback + BindKey)
```csharp
await services.Localization.LoadScriptableLocaleAsync("l10n/en", asFallback: true, ct);
await services.Localization.LoadScriptableLocaleAsync("l10n/vi", asFallback: false, ct);
// Hoặc UniTask: await services.Localization.LoadScriptableLocaleUniTaskAsync("l10n/vi", cancellationToken: ct);

// Tự cập nhật mỗi khi đổi ngôn ngữ; an toàn Format khi thiếu/lỗi placeholder:
_leases.Add(services.Localization.BindKey("ui.welcome", text => titleLabel.text = text));
string msg = services.Localization.Format("ui.gold_gained", 250);
```

### 3.17. Red Dot Tree (O(depth) + LeaseBag Binding)
```csharp
_leases.Add(services.RedDot.Bind("Menu", total => badgeText.text = total.ToString()));
_leases.Add(services.RedDot.BindFlag("Menu/Shop", active => shopDotGo.SetActive(active)));

services.RedDot.SetCount("Menu/Shop/Daily/FreePack", 2); // Tự cộng lên Menu/Shop & Menu
services.RedDot.ClearPath("Menu/Shop/Daily");
```

### 3.18. UI Modal Dialog & Pooled Toast Queue
```csharp
// Modal Dialog (tự hủy/trả kết quả an toàn khi bấm Back, cancel token hoặc UIManager.Dispose):
DialogChoice choice = await services.UI.ConfirmAsync(
    "ui/confirm_dialog", "Thoát game", "Lưu tiến trình trước khi thoát?",
    lifetime: UIViewLifetime.Pooled, cancellationToken: ct);

// Pooled Toast Queue (không khóa UI input, tái sử dụng Addressables InstanceLease):
services.UI.Toasts.DefaultToastKey = "ui/toast";
services.UI.Toasts.MaxVisibleToasts = 2;
services.UI.Toasts.Enqueue("Đã lưu game thành công!", durationSeconds: 2f);
```

### 3.19. TweenService & CanvasGroupSceneTransition
```csharp
// Tween unscaled cho UI / scaled tôn trọng TimeService.Pause:
TweenHandle fade = services.Tweens.TweenFloat(0f, 1f, 0.25f, a => cg.alpha = a, Ease.OutQuad, useUnscaledTime: true);
await fade.AwaitAsync(ct); // Hoặc fade.AwaitUniTaskAsync(ct) khi bật ZEFF_UNITASK

// Tích hợp sẵn cho SceneFlowService:
var transition = new CanvasGroupSceneTransition(services.Tweens, loadingOverlayCg, fadeSeconds: 0.25f);
await services.SceneFlow.LoadSceneAsync(SceneLoadRequest.FromAddressables("scene/play"), transition: transition, cancellationToken: ct);
```

*(Xem ví dụ đầy đủ chạy được trong `Samples~/BasicUsage/FrameworkSampleController.cs` và `Samples~/BasicUsage/PooledProjectileExample.cs`.)*

---

## 4. Bảng quyền sở hữu tài nguyên

| Tài nguyên | Ai tạo / load | Ai giữ tham chiếu | Ai release / dispose | Khi nào thực hiện |
| --- | --- | --- | --- | --- |
| `EventSubscription` | `EventBus.Subscribe<T>` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `Dispose()` hoặc `EventBus.Dispose()` | Khi rời scene / `OnDestroy` |
| `BindableSubscription` (Observables / RedDot / Localization) | `BindableProperty`/`BindableList`/`RedDotService.Bind*`/`LocalizationService.BindKey` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `Dispose()` hoặc service chủ quản gọi `Dispose()` | Khi UI view đóng / `OnDestroy` |
| Locale `AssetLease<ScriptableLocalizationTable>` | `LocalizationService.LoadScriptableLocaleAsync` | `LocalizationService` (`_activeLease`, `_fallbackLease`) | `LocalizationService` (hoán đổi khi bảng mới load xong hoặc trong `Dispose()` trước `Addressables`) | Khi đổi locale mới thành công hoặc shutdown |
| JSON `AssetLease<TextAsset>` trong `LocalizationService` | `LocalizationService.LoadJsonLocaleAsync` | Tạm thời trong lúc parse | `LocalizationService` (`finally { lease.Release(); }`) | Ngay sau khi parse thành `MemoryLocalizationTable` |
| `InputBlockLease` / `InputContextLease` & `UIInputBridge` | `InputContextService` / `UIInputBridge.AttachTransitionBlocker` | Caller / `FrameworkBootstrap` | Caller gọi `Release()`/`Dispose()` hoặc `InputContextService.Dispose()` | Khi modal/cutscene/transition UI kết thúc / `OnDestroy` |
| Data Table leases (`AssetLease<TTable>`, `AssetGroupLease<TRow>`) | `DataRegistry.LoadScriptableTableAsync` / `LoadAssetRowsByLabelAsync` | `DataRegistry` (`_tables`) | `DataRegistry.UnloadTable` / `UnloadAll` / `Dispose()` (trước `Addressables`) | Khi gỡ bảng hoặc shutdown |
| JSON `AssetLease<TextAsset>` trong `DataRegistry` | `DataRegistry.LoadJsonTableAsync` | Tạm thời trong lúc parse | `DataRegistry.LoadJsonTableAsync` (`finally { lease.Release(); }`) | Ngay sau khi parse thành `MemoryDataTable` |
| Save files (`.json`, `.tmp`, `.bak`) | `AtomicFileSaveStorage.WriteAtomic` | Ổ đĩa (`persistentDataPath/ZeffSave`) | `SaveService.Delete(slot)` | Khi reset/xóa slot save |
| `AudioSettingsSaveAdapter` subscription | `AttachAutoSave(...)` | Caller / `FrameworkBootstrap` | Caller / `FrameworkBootstrap.OnDestroy()` | Trước `FrameworkServices.Dispose()` |
| `PauseLease` / `TimeScaleOverrideLease` | `TimeScaleController` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `Release()`/`Dispose()` hoặc `TimeService.Dispose()` | Khi popup/cutscene kết thúc / `OnDestroy` |
| Active tweens & awaiters (`TweenHandle`) | `TweenService.Tween*` | `TweenService` (`_tweens`) | `TweenService.Tick()` khi xong, `Cancel()`, `KillAll()`, hoặc `Dispose()` (trước `Time`) | Khi hết duration, hủy hoặc shutdown |
| Sequence `TimerHandle` & `AsyncCommandQueue` tokens | `SequenceTimeHelper` / `AsyncCommandQueue` | `AsyncCommandQueue` / tác vụ đang chạy | `AsyncCommandQueue.CancelAll()` / `Dispose()` (trước `Time`) hoặc cancellation token | Khi hủy hàng đợi hoặc shutdown |
| `MusicDuckLease` | `MusicPlayer.AcquireDuckLease` | Caller | Caller gọi `Release()`/`Dispose()` hoặc `MusicPlayer.Dispose()` | Khi hội thoại/cảnh báo kết thúc |
| `AssetLease<T>` / `AssetGroupLease<T>` | `AddressablesAssetLoader.LoadAssetAsync` / `LoadAssetsByLabelAsync` | Caller (khuyến nghị đưa vào `LeaseBag`) | Caller gọi `lease.Release()` hoặc `LeaseBag.Dispose()` (fallback: `AddressablesAssetLoader.Dispose()`) | Ngay khi caller không dùng asset nữa / `OnDestroy` / đổi scene |
| `InstanceLease` | `AddressablesAssetLoader.InstantiateAsync` / `InstantiateUniTaskAsync` | Caller | Caller gọi `lease.Release()` (`Addressables.ReleaseInstance`) | Khi hủy object / `OnDestroy` / đổi scene |
| `InstanceLease` của UI views & Dialog | `UIManager.ShowAsync` / `ShowDialogAsync` / `ConfirmAsync` | `UIManager` (active stack hoặc `_pooledViews`) | `UIManager.CloseAsync` (với `DestroyOnClose`), `ClearCachedViews()`, hoặc `UIManager.Dispose()` | Khi đóng view hoặc shutdown (`UI` dispose **trước** `Addressables`) |
| `InstanceLease` của Pooled Toast views | `UIToastQueue.Enqueue` | `UIToastQueue` (`_activeToasts`, `_toastPool`) | `UIToastQueue.ClearPool()` / `UIManager.Dispose()` | Khi dọn cache toast hoặc shutdown (trước `Addressables`) |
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
   - Core assemblies chỉ dùng `System.Threading.Tasks.Task` và expose primitive callback không cấp phát `Task` (`PendingAddressablesOperation<T>`, `BeginEnsurePrefabLoaded`, `BeginPlayAddressable`, `PendingSceneOperation<T>`, `BeginAcquireViewInstance`, `TweenHandle`).
   - `ZeffStudio.Framework.UniTask.asmdef` dùng `versionDefines` (`com.cysharp.unitask` -> `ZEFF_UNITASK`) + `defineConstraints: ["ZEFF_UNITASK", "!ZEFF_DISABLE_UNITASK"]` và bọc `#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK` trong từng file.
3. **Tránh namespace trùng tên kiểu Unity (`Timing`, `InputRouting`, `Tweening`)**:
   - C# ưu tiên tìm child namespace `ZeffStudio.Framework.Time` / `.Input` / `.Motion` trước `using UnityEngine;`, nên đặt tên `ZeffStudio.Framework.Time`, `ZeffStudio.Framework.Input`, hoặc `ZeffStudio.Framework.Motion` sẽ che khuất `UnityEngine.Time`, `UnityEngine.Input`, hoặc `UnityEngine.Motion` (Unity 6) ở mọi file nằm trong `namespace ZeffStudio.Framework.*`. Đã phòng tránh triệt để bằng **`Timing`**, **`InputRouting`**, và **`Tweening`**.
4. **Hoán đổi lease nguyên tử cho `LocalizationService` & tách `BindFlag` ở `RedDotService`**:
   - Khi chuyển ngôn ngữ qua `LoadScriptableLocaleAsync` / `LoadJsonLocaleAsync`, `LocalizationService` tải xong và validate bảng mới trước khi cập nhật `_activeTable` và gọi `lease.Release()` cho bảng cũ; nếu load lỗi hoặc bị supersede bởi yêu cầu chuyển locale mới hơn (theo version counter), lease thừa bị hủy ngay và UI không bao giờ trắng text giữa chừng.
   - `RedDotService.BindFlag` khử trùng trạng thái boolean liên tiếp (chỉ báo khi cờ thực sự chuyển giữa `true <-> false`) giúp UI badge `SetActive` không bị gọi dư khi leaf đổi số lượng giữa các giá trị dương.
5. **Thứ tự Rent/Return của Pooling & Prewarm rải frame**:
   - Lúc `Rent`: áp dụng parent + position/rotation + `SetActive(true)` **trước** khi gọi `IPoolable.OnRentFromPool()`.
   - Lúc `Return`: gọi `IPoolable.OnReturnToPool()` khi GameObject vẫn active, sau đó mới `SetActive(false)` và đưa về container.
   - `PrewarmSpreadAsync` tận dụng cơ chế idempotent `ObjectPool.Prewarm(targetIdle)` theo từng bước `instancesPerFrame`.
6. **Chống lỗi phổ biến của Audio trong Unity**:
   - Chống double-attenuation với `AudioMixer`, chống thu hồi nhầm `AudioSource` khi pause, dùng generational `AudioPlaybackHandle`.
   - Kiểm tra `maxConcurrentVoices` & `cooldownSeconds` **trước** khi bắt đầu tải Addressables trong `SfxPlayer.BeginPlayAddressable` (tránh tải thừa khi bị chặn).
7. **Giữ `Save` tách rời `Audio` và `UI` tách rời `Input` (`DAG` sạch via `Bootstrap`)**:
   - `SaveService` chỉ phụ thuộc `Common` và dùng `SaveEnvelope` bọc phiên bản + `payloadJson`. `AudioSettingsSaveAdapter` đặt tại `Bootstrap`.
   - `UI` chỉ phụ thuộc `Addressables`/`Common` và `Input` chỉ phụ thuộc `Common`/`Observables`; `UIInputBridge` đặt tại `Bootstrap` nối `UIManager.InputLockChanged` với `InputContextService`.
   - `UIToastQueue` chạy độc lập khỏi `UIManager.IsInputLocked` để thông báo nổi không khóa thao tác màn hình hay modal dialog.
8. **Chuẩn hóa cache key cho UI Pooled Views & giải phóng sớm `TextAsset` ở `DataRegistry` / `LocalizationService`**:
   - `UIManager` & `UIToastQueue` dùng `AddressablesAssetLoader.DescribeKey(key)` (thay vì `key.ToString()`).
   - `DataRegistry.LoadJsonTableAsync` và `LocalizationService.LoadJsonLocaleAsync` giải phóng ngay `AssetLease<TextAsset>` trong `finally` sau khi parse.
9. **Không Singleton runtime, vẫn debug được trong Editor**:
   - `FrameworkServices` được truyền/inject tường minh (14 service + `Tick` + teardown ngược chiều phụ thuộc `#13 -> #1`). `FrameworkDebugRegistry` chỉ đăng ký dưới `#if UNITY_EDITOR`.

---

## 6. Cách kiểm tra trong Editor, kết quả thực tế và phần chưa kiểm tra

### 6.1. Đã kiểm tra trong môi trường hiện tại (Linux VM không có Unity Editor)
- **Kiểm tra JSON (`json.load`)**: `23/23` file (`package.json` và `22` file `.asmdef`) hợp lệ 100%.
- **Kiểm tra `.meta` UPM**: `157` file `.meta` hợp lệ với `157` GUID 32-hex duy nhất (`0` thiếu, `0` thừa, `0` sai định dạng, `0` trùng).
- **Biên dịch C# 9.0 nghiêm ngặt (`TreatWarningsAsErrors=true`, `.NET SDK 8`) + chạy bộ unit test (dùng Unity/Addressables/UniTask stubs)** trên cả 3 cấu hình cờ:
  1. **Mode A (`Task only`, không `ZEFF_UNITASK`, không `UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error — **41/41 test PASS**.
  2. **Mode B (`ZEFF_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error (gồm toàn bộ `Runtime/`, `Runtime/UniTask/`, `Editor/`, `Samples~/`, `Tests/`) — **46/46 test PASS** (bao gồm `UniTaskIntegrationTests`, `UniTaskBatch1Tests`, `UniTaskBatch2Tests`, `UniTaskBatch4Tests`, `UniTaskBatch5Tests`).
  3. **Mode C (`ZEFF_UNITASK;ZEFF_DISABLE_UNITASK;UNITY_EDITOR`)**: Biên dịch sạch 0 warning/0 error, xác nhận `AsyncBackendInfo.IsUniTaskEnabled == false` — **41/41 test PASS**.
- Các luồng đã được unit test xác nhận tự động:
  - **Localization**: `LoadScriptableLocaleAsync` (giữ lease cũ khi load bảng mới lỗi, tự giải phóng lease thừa khi bị supersede bởi locale mới hơn, đổi sang `MemoryLocalizationTable` / `LoadJsonLocaleAsync`), fallback locale, `Format` an toàn không ném ngoại lệ UI khi sai format string, `BindKey` tự đẩy text mới khi đổi ngôn ngữ + dọn qua `LeaseBag`, và `ValidateEntries` phát hiện key trống / trùng key.
  - **RedDot**: truyền tổng đếm $O(\text{depth})$ từ leaf lên tổ tiên kể cả khi bind trước khi tạo node con, chuẩn hóa dấu `/`, `BindFlag` chỉ bắn khi đổi trạng thái `false <-> true`, `ClearPath` cập nhật đúng tổ tiên, `CopyActiveNodesDebugInfo`, từ chối path lỗi, `LeaseBag.Dispose()` & `ClearAll()`.
  - **UI Dialog & Toast Queue**: `ShowDialogAsync` / `ConfirmAsync` trả kết quả `DialogChoice`, xử lý nút Back (`DefaultDismissResult`), caller cancellation trước/sau khi mở, hỗ trợ tái sử dụng dialog `Pooled`; `UIToastQueue` giữ `MaxVisibleToasts` không khóa input UI, xếp hàng & tái sử dụng toast pool khi hết hạn, hỗ trợ `ToastOverflowPolicy.RecycleOldest` và giải phóng sạch `InstanceLease` khi `Dispose()`.
  - **Tweening**: `TweenService` phân biệt `useUnscaledTime: true` (chạy xuyên `TimeService.PauseLease`) vs `false`, `Pause`/`Resume`/`Cancel`/`Complete`, `AwaitAsync`, và `CanvasGroupSceneTransition` fade 0->1->0 + báo progress cho `SceneFlowService`.
  - **UniTask Batch 1–5**: xác nhận toàn bộ 11 nhóm `UniTask` extensions (`LocalizationUniTaskExtensions`, `TweeningUniTaskExtensions`, `UIUniTaskExtensions.ShowDialogUniTaskAsync`/`ConfirmUniTaskAsync`, v.v.) biên dịch & pass khi bật `ZEFF_UNITASK` và cô lập hoàn toàn khi tắt.
  - Observables, Input (`InputRouting` & `UIInputBridge`), Data (`DataRegistry`), Sequencing (`AsyncSequenceBuilder` & `AsyncCommandQueue`), Messaging, Save (`AtomicFileSaveStorage` & `AudioSettingsSaveAdapter`), Time (`Timing`), StateMachine, Addressables, Pooling, Audio, SceneFlow, UI Stack, Common & Bootstrap (`14` services + teardown ngược `UI -> SceneFlow -> Audio -> Pools -> Data -> Localization -> Addressables -> Sequences -> Input -> Tweens -> Time -> RedDot -> Events`).

- **Đã kiểm tra biên dịch thực tế trên Unity Editor trước Đợt 1 (phản hồi người dùng)**:
  - Toàn bộ `Runtime/`, `Editor/`, `Samples~/` trước Đợt 1 biên dịch sạch (0 lỗi); đã sửa 12 vị trí `CS1729` trong `Tests/Runtime/` sang `TestAssetFactory.CreateAudioClip(...)`.
  - Đã tạo đủ `.meta` (`fileFormatVersion: 2`, GUID 32-hex duy nhất) cho toàn bộ file/thư mục ngoài dotfile và `Samples~/` (cập nhật lên `157` file sau Đợt 5).
  - Đã hoàn thiện bộ 3 cửa sổ **UI Toolkit (`UnityEngine.UIElements`)** hỗ trợ Dark/Light skin (`FrameworkWelcomeWindow` 10 chủ đề với **10 style bố cục chuyển đổi trực tiếp**, `FrameworkDebuggerWindow` có KPI + Systems gồm Input/Data/Sequences/Toasts/Localization/RedDot/Tweening, `FrameworkValidatorWindow` quét thêm `DataTableAssetBase` & `LocalizationTableAssetBase`).

### 6.2. Cách kiểm tra thực tế trong Unity Editor (phần CHƯA kiểm tra vì môi trường không có Unity Editor)
1. Cài/cập nhật package `com.zeffstudio.framework` (**`v0.6.0`**) trong Unity 2022.3 LTS hoặc Unity 6 qua **Package Manager**.
2. Cài `com.unity.addressables` (1.21+ hoặc 2.x) và mở **Window -> General -> Test Runner -> PlayMode**, chạy toàn bộ tests trong `ZeffStudio.Framework.Tests` (gồm `LocalizationTests`, `RedDotTests`, `UIDialogAndToastTests`, `TweeningTests`).
3. Kiểm tra giao diện **UI Toolkit** trên cả Dark/Light skin của 3 cửa sổ:
   - `Window -> Zeff Studio -> Getting Started Guide` (chuyển thử **cả 10 style** gồm chủ đề `09 L10n, RedDot & UI+` và `10 Task / UniTask`, xác nhận `EditorPrefs` nhớ style sau khi đóng/mở lại, nút copy code và nút `Không hiện lại nữa`).
   - `Window -> Zeff Studio -> Framework Debugger` (Play Mode: KPI strip, search filter, thanh dung lượng pool, tab `Systems` gồm `Input`, `Data Registry`, `Sequences`, `UI Toasts`, `Localization`, `Red Dot Tree`, `Tweening` và các nút action).
   - `Window -> Zeff Studio -> Framework Validator` (tạo 1 `ScriptableLocalizationTable` test có trùng key / giá trị trống để xác nhận quét ra Warning/Error và nút `Ping`).
4. Kiểm tra runtime Play Mode với `LocalizedTextBinder` (`TMP_Text` / `UnityEngine.UI.Text` thật), `JsonLocalizationTableParser` & `JsonDataTableParser` trên `TextAsset` JSON thật của `UnityEngine.JsonUtility`, `CanvasGroupSceneTransition` fade trong `SceneFlowService`, `UIDialogViewBase` & `UIToastViewBase`, Addressables Event Viewer, `UIInputBridge`, `PooledVfxAutoReturn`, remote download/label, `MusicDuckLease`, `AudioCue` voice limit/cooldown, `TimeService` pause leases, `SaveService` trên OS thật.
5. Cài `com.cysharp.unitask` (UPM) -> xác nhận `ZeffStudio.Framework.UniTask` và `ZeffStudio.Framework.UniTask.Tests` tự kích hoạt nhờ `versionDefines`, chạy lại Test Runner (gồm `UniTaskBatch1Tests`..`UniTaskBatch5Tests`), và thử `Tools -> Zeff Studio -> Async Flag -> Toggle ZEFF_DISABLE_UNITASK`.

---

## 7. Việc còn lại, bước tiếp theo và file nên đọc đầu tiên

### Việc còn lại / mở rộng gợi ý
- [ ] Xác nhận thực tế toàn bộ runtime module, PlayMode tests & giao diện 3 cửa sổ UI Toolkit của **v0.6.0** trong Unity Editor 2022.3 LTS và Unity 6.
- [ ] **Đợt 6 gợi ý**: Save Encryption / HMAC & Multi-slot (`Runtime/Save`), In-Game Debug Overlay (`Runtime/Diagnostics`), HTTP Client & `TextureLease` (`Runtime/Networking`), Analytics & Breadcrumbs (`Runtime/Analytics`), Spatial 3D Audio / Playlist / Mixer Snapshot (`Runtime/Audio`), Sample `MiniGameFlow` (`Samples~/`).

### File agent nên đọc đầu tiên ở phiên làm việc sau
1. `docs/FRAMEWORK_HANDOFF.md` (file này)
2. `AGENTS.md`
3. `Runtime/Bootstrap/FrameworkServices.cs` (điểm nối toàn bộ 14 module và thứ tự khởi tạo/dọn dẹp)
4. Module cụ thể cần chỉnh sửa (`Runtime/Observables/`, `Runtime/Messaging/`, `Runtime/Save/`, `Runtime/RedDot/`, `Runtime/Time/`, `Runtime/Tweening/`, `Runtime/Input/`, `Runtime/StateMachine/`, `Runtime/Sequencing/`, `Runtime/Addressables/`, `Runtime/Localization/`, `Runtime/Data/`, `Runtime/Pooling/`, `Runtime/Audio/`, `Runtime/SceneFlow/`, `Runtime/UI/`, `Runtime/UniTask/`, `Editor/`)

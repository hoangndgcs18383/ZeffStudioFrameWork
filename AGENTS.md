# AGENTS.md

Hướng dẫn làm việc trong repo `ZeffStudioFrameWork` (Unity UPM Package: `com.zeffstudio.framework`).
Đây là **nguồn quy tắc duy nhất** cho mọi AI agent (**Claude Code**, **OpenAI Codex**, **Gemini / Antigravity**); `CLAUDE.md` và `GEMINI.md` chỉ trỏ về file này.

## 1. Tài liệu bàn giao framework
- Đọc trước [docs/FRAMEWORK_HANDOFF.md](docs/FRAMEWORK_HANDOFF.md) để nắm kiến trúc, bảng module, quyền sở hữu tài nguyên, trạng thái kiểm thử và bước tiếp theo.

## 2. Quy ước cốt lõi
- Tương thích **Unity 2022.3 LTS+ / Unity 6 (C# 9.0, .NET Standard 2.1)** và **Addressables 1.21+ / 2.x**.
- Hỗ trợ cả **C# `Task`** và **`UniTask`**, tách biệt bằng flag biên dịch `ZEFF_UNITASK` (và cờ tắt chủ động `ZEFF_DISABLE_UNITASK`):
  - Core assemblies (`Common`, `Addressables`, `Pooling`, `Audio`, `Bootstrap`, và toàn bộ module runtime khác ngoài `Runtime/UniTask/`) **không** tham chiếu `UniTask` trực tiếp để luôn biên dịch sạch khi project không cài UniTask.
  - Mọi API `UniTask` nằm trong `Runtime/UniTask/` (`ZeffStudio.Framework.UniTask.asmdef` với `defineConstraints: ["ZEFF_UNITASK", "!ZEFF_DISABLE_UNITASK"]` và bọc `#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK`).
- Không dùng Singleton global hoặc `static event` cho các runtime service. Khởi tạo và dọn dẹp tường minh qua `FrameworkServices` / `FrameworkBootstrap`.
- Giữ rõ quyền sở hữu tài nguyên: mọi đường load/instantiate Addressables phải trả về lease (`AssetLease<T>` / `AssetGroupLease<T>` / `InstanceLease`), texture HTTP trả về `TextureLease`, và đều có đường release tương ứng.
- Chỉ thêm code vào `Runtime/Common/` khi nhiều module cùng dùng; tránh lớp gom chung kiểu `GameUtils`, `GlobalManager`, `Helper`.
- Mọi file và thư mục ngoài dotfile (`.gitignore`, `.git`) và thư mục kết thúc bằng `~` (`Samples~/`) **bắt buộc** phải có file `.meta` (`fileFormatVersion: 2`, GUID 32 ký tự hex duy nhất) được commit cùng repo, vì Unity mount Git UPM package ở chế độ immutable (`Library/PackageCache`) và sẽ bỏ qua mọi asset thiếu `.meta`.
- Cập nhật `docs/FRAMEWORK_HANDOFF.md` ngay khi thay đổi thiết kế, thêm module hoặc xác nhận kết quả test trong Unity Editor.

## 3. Quy ước đặt tên (Namespaces, Types, Methods)
- **Tránh che khuất kiểu của `UnityEngine`**: C# ưu tiên namespace con trước `using UnityEngine;`.
  - **Không** đặt `ZeffStudio.Framework.Time`, `.Input`, `.Motion`, `.Debug`, `.Random`, `.Object`.
  - Dùng tên không trùng: `Timing`, `InputRouting`, `Tweening`, `Diagnostics`.
- **File & kiểu**:
  - 1 class/struct public chính = 1 file trùng tên (`PascalCase.cs`).
  - Interface bắt đầu bằng `I` (`ISaveStorage`, `IHttpTransport`); class base trừu tượng kết thúc bằng `Base` (`UIViewBase`, `DataTableAssetBase`).
  - Đặt tên theo chức năng cụ thể (`EaseEvaluator`, `AudioVolumeController`, `JsonLocalizationTableParser`), tránh `Helper`, `Utils`, `CommonManager`.
- **Method**:
  - Async `Task` → hậu tố `Async` (`LoadAssetAsync`).
  - Extension `UniTask` → hậu tố `UniTaskAsync` (`LoadAssetUniTaskAsync`) trong `Runtime/UniTask/`.
  - Primitive callback không cấp phát `Task` → tiền tố `Begin` (`BeginLoadAsset`, `BeginSend`).
  - Hàm không throw, trả `bool` + `out` → tiền tố `Try` (`TryGet`, `TryDeserialize`, `TryHandleBack`).
  - Chép snapshot vào list tái sử dụng (giảm GC) → tiền tố `Copy` (`CopyActiveDebugInfo`, `CopyBreadcrumbs`).
  - Phân biệt rõ vòng đời giải phóng: `Release()` (trả lease/refcount), `Return()` (trả về pool), `Dispose()` (hủy sở hữu/object).

## 4. Quy ước đặt tên biến & field
- Private / internal field: `_camelCase` (`_activeLeases`, `_isDisposed`). Tránh `m_` hoặc bỏ dấu `_`.
- Static readonly nội bộ / `const`: `PascalCase` (`private const string LogModule = "Audio";`). Tránh `ALL_CAPS`.
- Parameter & local var: `camelCase` (`cancellationToken`, `sourceSlotKey`). Tránh tên đơn ký tự ngoài biến vòng lặp (`i`, `j`, `k`).
- Property: `PascalCase` (`ActiveCount`, `IsValid`).
- `[SerializeField]` private field: `camelCase` không gạch dưới (`audioConfig`, `fadeOverlay`) để đồng bộ Inspector.
- Class `[Serializable]` dùng với `JsonUtility`: `public` field `camelCase` (`public int schemaVersion;`) — **không** dùng auto-property `{ get; set; }` vì `JsonUtility` bỏ qua.
- Boolean: tiền tố `is` / `has` / `can` / `use` / `enable` (`isReleased`, `hasBackup`, `useUnscaledTime`).
- Biến thời gian / góc / tỷ lệ / âm lượng: **ghi rõ đơn vị** ở cuối (`durationSeconds`, `timeoutSeconds`, `averageFrameMs`, `progress01`, `volumeDb`).
- CancellationToken & callback: `cancellationToken` / `ct`, `onCompleted`, `onFailed`, `onCanceled` (tránh `cb`, `fn`, `token1`).
- Lease / Disposable: thể hiện rõ tài nguyên cần trả (`iconLease`, `pauseLease`, `duckLease`, `subscription`, tránh `tmp`, `obj`).

## 5. Tránh lỗi vặt C# 9.0 & Unity
- **Cấm cú pháp C# 10+ và API .NET 5+**: không dùng `record`, `init;`, `required`, file-scoped namespace (`namespace Foo;`), raw string literal `"""`, list pattern, `SHA256.HashData`, `CryptographicOperations.FixedTimeEquals`, `Random.Shared`, `ArgumentNullException.ThrowIfNull`.
- **Unity asset trong Unit Test**: không dùng `new AudioClip()`, `new Sprite()`, `new Material()` (`CS1729`). Dùng `AudioClip.Create(...)` hoặc factory test (`TestAssetFactory`).
- **Unity fake-null**: không dùng `?.` hoặc `??` trên `UnityEngine.Object` (`GameObject`, `Component`, `AudioSource`, `Texture2D`) vì có thể bỏ qua trạng thái đã `Destroy`; dùng `if (obj != null)`.
- **Số nguyên với `Mathf`**: dùng `Math.Min` / `Math.Max` cho `int`/`long` (tránh `CS0266` khi bật `TreatWarningsAsErrors`).
- **Legacy vs New Input System**: mọi lời gọi `UnityEngine.Input.*` phải bọc `#if ENABLE_LEGACY_INPUT_MANAGER || !ENABLE_INPUT_SYSTEM`.
- **Bridge `Task` → `UniTask`**: không giả định `.AsUniTask()` luôn sẵn có; ưu tiên `UniTaskCompletionSource` + callback `Begin*` hoặc `task.GetAwaiter().OnCompleted(...)` (theo mẫu `Runtime/UniTask/LocalizationUniTaskExtensions.cs`).
- **Background thread**: trong `Task.Run` / `ThreadPool.QueueUserWorkItem`, **không** gọi API `UnityEngine` (`Application.persistentDataPath`, `Time.*`, `Transform`, `JsonUtility`); lấy dữ liệu từ main thread trước khi chạy nền.
- **Addressables / Pooling / Networking**:
  - Dùng `AddressablesAssetLoader.DescribeKey(key)` làm cache key, không dùng `key.ToString()`.
  - Thứ tự Pool cố định: `Rent` (`SetActive(true)` → `OnRentFromPool()`); `Return` (`OnReturnToPool()` khi còn active → `SetActive(false)`).
  - `UnityWebRequest` luôn `Abort()` + `Dispose()` khi cancel/xong; `Texture2D` chưa cache hoặc refcount về `0` phải `Destroy`.
- **ScriptableObject & Editor**:
  - `ScriptableObject` chỉ lưu cấu hình tĩnh, không lưu state runtime.
  - Cửa sổ `Editor/` dùng UI Toolkit (`UnityEngine.UIElements`) + `FrameworkEditorTheme` (Dark/Light skin) và tự hủy texture tạm khi đóng cửa sổ.
- **Giữ tương thích ngược API public**: thêm overload/helper mới (vd `FromCueAttached`) thay vì thêm tham số mặc định vào method `public` cũ khi không cần.

## 6. Kiến trúc & chống sửa lan man
- Giữ **DAG phụ thuộc giữa `.asmdef`**: không tạo phụ thuộc vòng. Code nối giữa 2 module ngang hàng đặt trong `Runtime/Bootstrap/` (`UIInputBridge`, `AudioSettingsSaveAdapter`, `FrameworkDiagnosticsBridge`).
- Chỉ sửa đúng phạm vi được giao; không tự format lại toàn file hoặc đổi API cũ không liên quan.
- Khi thêm module mới, cập nhật đồng bộ theo chuỗi:
  `.asmdef` → `FrameworkServices` (Init & Reverse Dispose) → `Runtime/UniTask` → `Editor` (`Validator` / `Debugger` / `Welcome`) → `Tests` → `.meta` → `package.json` → `docs/FRAMEWORK_HANDOFF.md`.

## 7. Hiệu suất code (Unity, GC & Frame Budget)
- **Zero-GC trên hot path (`Update`, `LateUpdate`, `Tick`, vòng lặp bắn đạn/UI)**:
  - Cấm LINQ (`Select`, `Where`, `ToList`, `Any`, `OrderBy`) và tránh tạo mảng/`List` mới mỗi frame; dùng vòng `for` và buffer tái sử dụng (`_buffer.Clear(); CopyXxx(_buffer);`).
  - Tránh lambda capture (closure) mỗi frame trong `Tick`/`Update`; dùng method tĩnh hoặc field tái sử dụng.
  - Tránh boxing: ưu tiên `readonly struct` cho `EventBus`, comparer generic `IEqualityComparer<T>` cho `BindableProperty<T>`/`Dictionary`.
  - Tránh nối chuỗi (`$"..."`, `string.Format`) trong `Update`/`Tick`/`OnGUI` hoặc khi `LogLevel` đã tắt.
  - Tránh `foreach` trên interface (`IList<T>`, `IEnumerable<T>`) ở hot path; lặp bằng `for` theo index hoặc trực tiếp trên `List<T>`/`T[]`.
  - Dùng `StringComparison.Ordinal` khi so sánh key nội bộ (path, locale key, slot key, URL).
- **CPU, Unity API & thuật toán**:
  - Cache component & `Transform`; cấm `GetComponent<T>()`, `FindObjectOfType`, `GameObject.Find`, `Camera.main` lặp lại trong `Update`/`Tick`.
  - Không dùng `Resources.Load`, `SendMessage`/`BroadcastMessage` hoặc reflection trong runtime gameplay (chỉ dùng ở `Editor/` hoặc `Tests/`).
  - So sánh khoảng cách dùng `sqrMagnitude` thay vì `magnitude`.
  - Dùng cấu trúc dữ liệu đúng độ phức tạp: `Dictionary` $O(1)$ (`DataRegistry`, `LocalizationService`), cập nhật cây tăng dần $O(\text{depth})$ (`RedDotService`), duyệt ngược khi xóa khỏi `List<T>`, dùng `Queue<T>`/ring buffer thay vì `List.RemoveAt(0)`.
  - Cache `Animator.StringToHash` và `Shader.PropertyToID` thành `static readonly int`; ưu tiên `Physics.*NonAlloc` với buffer cố định.
- **Async & chống spike**:
  - Giữ lõi async chạy callback/handle (`Begin*`, `TweenHandle`) để nhánh `UniTask` zero-Task-allocation.
  - Không chặn main thread bằng `.Wait()`, `.Result`, `Thread.Sleep`.
  - Khởi tạo pool lớn bằng `PrewarmSpreadAsync` thay vì `Instantiate` dồn 1 frame.
  - Kiểm tra điều kiện rẻ trước khi gọi load/async đắt (vd kiểm tra `maxConcurrentVoices`/`cooldownSeconds` trước khi load Addressables trong `SfxPlayer`).
  - Gắn cancellation (`SceneCancellationScope`) và trả lease (`LeaseBag`) đầy đủ để tránh leak RAM/callback làm tụt FPS dần.
- **Bộ nhớ, Pooling & UI**:
  - Tái sử dụng object sinh/hủy liên tục qua `ObjectPool`/`AddressablesPrefabPool` có `MaxSize` hợp lý.
  - Giải phóng asset trung gian ngay sau khi parse (vd `TextAsset` JSON trong `finally`).
  - Tái sử dụng `Texture2D`/`Material` qua ref-counted `TextureLease`/shared material thay vì `Instantiate`/`Destroy` lặp lại.
  - Tách Canvas cập nhật liên tục khỏi Canvas tĩnh; tránh `ForceRebuildLayoutImmediate` liên tục; tắt `raycastTarget` trên phần tử trang trí; ưu tiên `UIViewLifetime.Pooled` cho popup dùng lặp.
- **Chống tối ưu sớm ("Đo trước, tối ưu sau")**:
  - Không đánh đổi khả năng đọc/debug ở code chạy 1 lần (`Awake`, `Editor`, loading) để tiết kiệm vài byte GC.
  - Mọi tối ưu phức tạp (custom pool, bit-packing, struct layout đặc biệt) phải có comment ngắn giải thích lý do và cách đo bằng **Unity Profiler / Memory Profiler / Frame Debugger**.

## 8. Checklist bắt buộc trước khi hoàn tất
- Kiểm tra JSON hợp lệ cho toàn bộ `package.json` và `*.asmdef`.
- Quét `.meta` toàn repo: `fileFormatVersion: 2`, GUID 32-hex duy nhất, `0` thiếu / `0` thừa / `0` trùng.
- Nếu có toolchain biên dịch/test, chạy đủ 3 chế độ cờ với `TreatWarningsAsErrors=true`: `Task-only`, `ZEFF_UNITASK`, và `ZEFF_UNITASK;ZEFF_DISABLE_UNITASK`.
- Báo rõ phần đã kiểm tra tự động và phần cần xác nhận trực tiếp trong Unity Editor.
- Không commit file tạm, scratch hoặc log build.

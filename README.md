# Zeff Studio Framework (`com.zeffstudio.framework`)

Shared Unity UPM framework providing:
- **Addressables** (`ZeffStudio.Framework.Addressables`): Explicit ownership via `AssetLease<T>` and `InstanceLease`, safe load failure handling, mid-load/scene-leave cancellation cleanup, and multi-caller handle isolation.
- **Pooling** (`ZeffStudio.Framework.Pooling`): `ObjectPool<T>`, `ComponentPool<T>`, `AddressablesPrefabPool<T>`, and `PoolRegistry` with `IPoolable` reset contract, double-return protection, and strict active+idle teardown before releasing Addressables prefab assets.
- **Audio** (`ZeffStudio.Framework.Audio`): Separate `MusicPlayer` (BGM + crossfade) and `SfxPlayer` (pooled `AudioSource`), `AudioMixer` + `AudioConfig`/`AudioCue` ScriptableObjects, safe source recycling only when finished/stopped, and Addressables `AudioClip` retention until all active playbacks finish.
- **Bootstrap** (`ZeffStudio.Framework.Bootstrap`): Explicit `FrameworkServices` & `FrameworkBootstrap` composition root (no global runtime Singletons).
- **Task & UniTask dual support** (`ZeffStudio.Framework.UniTask`): Core `System.Threading.Tasks.Task` API always works with zero external dependencies; optional zero-Task-allocation `UniTask` extensions are cleanly separated via the `ZEFF_UNITASK` scripting define flag (auto-enabled by `.asmdef` `versionDefines` when `com.cysharp.unitask` is installed, or toggled via `Tools -> Zeff Studio -> Async Flag`, and suppressible via `ZEFF_DISABLE_UNITASK`).
- **Editor Tools** (`ZeffStudio.Framework.Editor`): Live Play Mode debugger (`Window -> Zeff Studio -> Framework Debugger`) and custom `AudioCue` Inspector.

See [docs/FRAMEWORK_HANDOFF.md](docs/FRAMEWORK_HANDOFF.md) for architecture details, resource ownership tables, usage snippets, and verification status.

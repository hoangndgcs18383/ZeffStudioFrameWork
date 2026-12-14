using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Data;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Tests
{
    public sealed class DataRegistryTests
    {
        [Serializable]
        public sealed class ItemRow : IDataRow<string>
        {
            public string id;
            public int cost;
            public string Id => id;
        }

        public sealed class TestItemTable : ScriptableDataTable<string, ItemRow>
        {
            protected override void ValidateCustomRow(int index, ItemRow row, List<string> errors)
            {
                if (row != null && row.cost < 0)
                {
                    errors.Add($"Row[{index}] cost cannot be negative.");
                }
            }
        }

        public sealed class ScriptableBadgeAsset : ScriptableObject, IDataRow<string>
        {
            public string id;
            public string Id => id;
        }

        [Serializable]
        public sealed class JsonEnemyRow : IDataRow<int>
        {
            public int id;
            public string name;
            public int Id => id;
        }

        [Test]
        public async Task DataRegistry_LoadsScriptableLabelAndJsonTables_ValidatesDuplicates_AndDisposesLeasesCleanly()
        {
            var logSink = new RecordingLogSink();
            var logger = new FrameworkLogger(FrameworkLogLevel.Warning, logSink);
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, logger);
            var pools = new PoolRegistry(loader, null, logger);
            var audio = new AudioService(
                new AudioVolumeController(),
                new MusicPlayer(loader, new AudioVolumeController(), new FakeAudioSourceAdapter(), new FakeAudioSourceAdapter(), 0f, logger),
                new SfxPlayer(loader, new AudioVolumeController(), new ObjectPool<IAudioSourceAdapter>(() => new FakeAudioSourceAdapter()), true, () => false, logger));

            using var services = new FrameworkServices(logger, loader, pools, audio, "DataTest");

            // 1. ScriptableDataTable validation & duplicate key handling.
            TestItemTable itemTable = ScriptableObject.CreateInstance<TestItemTable>();
            itemTable.name = "Items";
            itemTable.SetRows(new[]
            {
                new ItemRow { id = "potion", cost = 50 },
                new ItemRow { id = "potion", cost = 999 }, // duplicate key
                new ItemRow { id = "bomb", cost = -10 }    // custom error
            });

            IReadOnlyList<string> validationErrors = itemTable.ValidateRows();
            Assert.AreEqual(2, validationErrors.Count);

            Task<IReadOnlyDataTable<string, ItemRow>> loadItemsTask =
                services.Data.LoadScriptableTableAsync<TestItemTable, string, ItemRow>("data/items");
            backend.LastOperation<TestItemTable>().CompleteSuccess(itemTable);
            IReadOnlyDataTable<string, ItemRow> loadedItems = await loadItemsTask;

            Assert.AreEqual(2, loadedItems.Count);
            Assert.AreEqual(50, services.Data.GetRequiredRow<string, ItemRow>("potion").cost);
            Assert.AreEqual(1, backend.GetActiveRefCount("data/items"));
            Assert.AreEqual(1, services.Data.OwnedLeaseCount);

            // 2. LoadAssetRowsByLabelAsync retains AssetGroupLease<T>.
            ScriptableBadgeAsset badgeA = ScriptableObject.CreateInstance<ScriptableBadgeAsset>();
            badgeA.id = "vip";
            ScriptableBadgeAsset badgeB = ScriptableObject.CreateInstance<ScriptableBadgeAsset>();
            badgeB.id = "mvp";

            Task<IReadOnlyDataTable<string, ScriptableBadgeAsset>> loadBadgesTask =
                services.Data.LoadAssetRowsByLabelAsync<string, ScriptableBadgeAsset>("badges_all");
            backend.LastOperation<IList<ScriptableBadgeAsset>>().CompleteSuccess(new[] { badgeA, badgeB });
            await loadBadgesTask;

            Assert.IsTrue(services.Data.TryGetRow("mvp", out ScriptableBadgeAsset mvp));
            Assert.AreSame(badgeB, mvp);
            Assert.AreEqual(1, backend.GetActiveRefCount("badges_all"));
            Assert.AreEqual(2, services.Data.OwnedLeaseCount);

            // 3. LoadJsonTableAsync releases TextAsset Addressables lease immediately after parsing.
            var textAsset = new TextAsset("1:Slime\n2:Dragon");
            Task<IReadOnlyDataTable<int, JsonEnemyRow>> loadJsonTask = services.Data.LoadJsonTableAsync<int, JsonEnemyRow>(
                "data/enemies_json",
                customParser: raw =>
                {
                    var parsed = new List<JsonEnemyRow>();
                    string[] lines = raw.Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string[] parts = lines[i].Split(':');
                        parsed.Add(new JsonEnemyRow { id = int.Parse(parts[0]), name = parts[1] });
                    }

                    return parsed;
                },
                tableName: "Enemies");
            backend.LastOperation<TextAsset>().CompleteSuccess(textAsset);
            IReadOnlyDataTable<int, JsonEnemyRow> enemies = await loadJsonTask;

            Assert.AreEqual("Enemies", enemies.TableName);
            Assert.AreEqual("Dragon", enemies.GetRequired(2).name);
            Assert.AreEqual(0, backend.GetActiveRefCount("data/enemies_json"));
            Assert.AreEqual(3, services.Data.LoadedTableCount);
            Assert.AreEqual(2, services.Data.OwnedLeaseCount);

            // Unload single table releases only its lease; FrameworkServices.Dispose releases the rest before Addressables.
            Assert.IsTrue(services.Data.UnloadTable<string, ItemRow>());
            Assert.AreEqual(0, backend.GetActiveRefCount("data/items"));
            Assert.AreEqual(1, backend.GetActiveRefCount("badges_all"));

            services.Dispose();
            Assert.IsTrue(services.Data.IsDisposed);
            Assert.AreEqual(0, backend.GetActiveRefCount("badges_all"));
            Assert.AreEqual(0, loader.ActiveTotalLeaseCount);
        }
    }
}

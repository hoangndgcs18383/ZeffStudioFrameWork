#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Data;
using ZeffStudio.Framework.Sequencing;
using ZeffStudio.Framework.Timing;
using ZeffStudio.Framework.UniTaskIntegration;

namespace ZeffStudio.Framework.Tests.UniTaskIntegration
{
    public sealed class UniTaskBatch4Tests
    {
        [Test]
        public async Task UniTaskExtensions_Batch4DataAndSequencing_WorkWithFlagEnabled()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            var backend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(backend, logger);
            using var data = new DataRegistry(loader, logger);
            using var time = new TimeService(logger: logger);
            using var queue = new AsyncCommandQueue(time, logger);

            DataRegistryTests.TestItemTable table = ScriptableObject.CreateInstance<DataRegistryTests.TestItemTable>();
            table.SetRows(new[]
            {
                new DataRegistryTests.ItemRow { id = "key_gold", cost = 250 }
            });

            UniTask<IReadOnlyDataTable<string, DataRegistryTests.ItemRow>> loadTask =
                data.LoadScriptableTableUniTaskAsync<DataRegistryTests.TestItemTable, string, DataRegistryTests.ItemRow>("data/uni_items");
            backend.LastOperation<DataRegistryTests.TestItemTable>().CompleteSuccess(table);
            IReadOnlyDataTable<string, DataRegistryTests.ItemRow> loaded = await loadTask;
            Assert.AreEqual(250, loaded.GetRequired("key_gold").cost);

            int counter = 0;
            SequenceExecutionResult res = await new AsyncSequenceBuilder(time, logger)
                .ThenUniTask("UniStep", async _ =>
                {
                    await UniTask.CompletedTask;
                    counter += 10;
                })
                .TryExecuteUniTaskAsync(cancellationToken: CancellationToken.None);

            Assert.IsTrue(res.Succeeded);
            Assert.AreEqual(10, counter);

            int queuedResult = await queue.EnqueueUniTaskAsync(
                "Calc",
                _ => UniTask.FromResult(counter + 7),
                CancellationToken.None);
            Assert.AreEqual(17, queuedResult);
        }
    }
}
#endif

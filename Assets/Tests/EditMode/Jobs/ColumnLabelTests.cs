// The Jobs tab reads _columnLabels by column index; it must stay the same length as JobColumns so a
// header can never silently render blank. UNITY_EDITOR-gated because WorkManager is Unity-side and the
// offline JobsCore test project links this folder without the gameplay assembly.
#if UNITY_EDITOR
using NUnit.Framework;
using Zombera.Characters.Work;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Jobs
{
    public sealed class ColumnLabelTests
    {
        [Test]
        public void EveryColumnHasALabelAndThereAreNoExtras()
        {
            for (var column = 0; column < JobColumns.Count; column++)
            {
                Assert.IsNotNull(WorkManager.ColumnLabelAt(column), "no label at " + column);
            }

            Assert.IsNull(WorkManager.ColumnLabelAt(JobColumns.Count), "more labels than columns");
            Assert.AreEqual("Farm", WorkManager.ColumnLabelAt(JobColumns.FarmIndex));
        }
    }
}
#endif

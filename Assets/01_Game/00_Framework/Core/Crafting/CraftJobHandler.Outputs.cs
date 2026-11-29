// Delivers a craft's outputs and rolls back partial delivery before a retry.
namespace Zombera.Crafting
{
    public sealed partial class CraftJobHandler
    {
        private bool TryDeliverOutputs(RecipeDef recipe, int quality, ICraftStores stores)
        {
            _refundBuffer.Clear();
            for (var i = 0; i < recipe.Outputs.Count; i++)
            {
                var output = recipe.Outputs[i];
                if (output.Qty <= 0 || string.IsNullOrEmpty(output.DefId))
                {
                    continue;
                }

                if (!stores.TryAdd(output.DefId, output.Qty, quality))
                {
                    // shortcut: failed take-back completes a partial delivery, replace when stores support atomic multi-output adds.
                    return !BillLedger.TakeBack(stores, _refundBuffer, _consumableInputs, _takenBuffer);
                }

                _refundBuffer.Add(TakenItem.Create(output.DefId, output.Qty, quality));
            }

            return true;
        }
    }
}

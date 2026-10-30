// Witness ledger pull, cursor advance and gap accounting.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        private void PullFeed()
        {
            if (_source == null) return;
            int batch = _feedBuffer.Length;
            while (true)
            {
                int count = _source.CopySince(_cursor, _feedBuffer);
                if (count <= 0) return;
                if (count > batch) count = batch;

                for (int i = 0; i < count; i++)
                {
                    AcceptRecord(_feedBuffer[i]);
                }
                if (count < batch) return;
            }
        }

        private void AcceptRecord(WitnessView record)
        {
            DetectGap(record.Sequence);
            _cursor = record.Sequence;
            if (!CrimeCatalog.IsCrime(record.Crime)) return;
            AdmitRecord(record);
        }

        private void DetectGap(uint sequence)
        {
            uint expected = _cursor + 1u;
            if (sequence <= expected) return;

            int gap = (int)(sequence - expected);
            _ledgerGapRecords += gap;
            if (_gapEventEmitted) return;

            _gapEventEmitted = true;
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.LedgerGap;
            e.Sequence = sequence;
            e.Seconds = gap;
            Emit(e);
        }
    }
}

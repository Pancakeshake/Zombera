// NpcWallet restock responsibility: daily cash regen and the 3-day template reroll.
using System;
using System.Collections.Generic;

namespace Zombera.Economy
{
    public sealed partial class NpcWallet
    {
        public void AdvanceDay(int day, double collapse01)
        {
            if (day <= _lastAdvancedDay)
            {
                return;
            }

            if (collapse01 >= _tuning.RestockCollapseStop)
            {
                _lastAdvancedDay = day;
                return;
            }

            for (var d = _lastAdvancedDay + 1; d <= day; d++)
            {
                RegenerateCash();
                if (_isTrader && d - _restockDay >= _tuning.RestockDays)
                {
                    Restock(d);
                }
            }

            _lastAdvancedDay = day;
        }

        private void Restock(int day)
        {
            var fresh = StockGenerator.GenerateTraderLines(_seed, day, _template, _tuning);
            var next = new List<NpcWalletLine>(_lines.Count + fresh.Count);
            var removed = new List<NpcWalletLine>();
            var removedKeys = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (line.Removed)
                {
                    removed.Add(line);
                    removedKeys.Add(CompositeKey(
                        line.DefId,
                        line.Quality,
                        line.StolenFromOwnerKey));
                }
                else if (line.Source == WalletLineSource.Player && line.Quantity > 0)
                {
                    next.Add(line);
                }
            }

            for (var i = 0; i < fresh.Count; i++)
            {
                var line = fresh[i];
                if (!removedKeys.Contains(CompositeKey(
                    line.DefId,
                    line.Quality,
                    line.StolenFromOwnerKey)))
                {
                    next.Add(line);
                }
            }

            for (var i = 0; i < removed.Count; i++)
            {
                next.Add(removed[i]);
            }

            _lines = next;
            AssignLineIds();
            _restockDay = day;
            BumpVersion();
        }

        private void RegenerateCash()
        {
            if (_cash >= _startCash)
            {
                return;
            }

            var gap = _startCash - _cash;
            var gain = (int)Math.Ceiling(gap * _tuning.RestockCashFraction);
            var next = _cash + gain;
            _cash = next > _startCash ? _startCash : next;
            BumpVersion();
        }
    }
}

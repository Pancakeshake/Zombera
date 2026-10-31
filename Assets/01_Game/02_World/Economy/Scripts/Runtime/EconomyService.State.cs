// Save seam: ledger deltas plus the transaction id counter, with old/empty saves restoring an empty ledger.
using System;
using System.Globalization;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Economy.Host
{
    public sealed partial class EconomyService
    {
        private const string StateHeader = "v1";

        public string CaptureState()
        {
            if (_ledger == null) return string.Empty;
            var nextId = _transactions != null ? _transactions.NextTransactionId : 1;
            return StateHeader + "\n"
                + nextId.ToString(CultureInfo.InvariantCulture) + "\n"
                + _ledger.Serialise();
        }

        public void RestoreState(string state)
        {
            CloseSession();
            if (_ledger == null || IsPreWorldState())
            {
                _pendingRestore = state;
                return;
            }

            var nextId = 1;
            var ledgerText = string.Empty;
            if (!string.IsNullOrEmpty(state) && TryReadState(state, out nextId, out ledgerText))
            {
                // Parsed below; a malformed document falls back to an empty ledger rather than failing the load.
            }

            _ledger = new NpcWalletLedger();
            try
            {
                _ledger.Deserialise(ledgerText, Tuning);
            }
            catch (FormatException ex)
            {
                _ledger = new NpcWalletLedger();
                Debug.LogWarning("[Economy] wallet state could not be parsed; starting with an empty ledger. " + ex.Message);
            }

            if (_transactions == null) _transactions = new TradeTransaction(Tuning);
            SetNextTransactionId(nextId);
        }

        private static bool IsPreWorldState()
        {
            if (!GameManager.HasInstance) return true;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.MainMenu || state == GameState.Booting;
        }

        private static bool TryReadState(string state, out int nextId, out string ledgerText)
        {
            nextId = 1;
            ledgerText = string.Empty;

            var firstBreak = state.IndexOf('\n');
            if (firstBreak < 0) return false;
            if (!string.Equals(state.Substring(0, firstBreak), StateHeader, StringComparison.Ordinal)) return false;

            var secondBreak = state.IndexOf('\n', firstBreak + 1);
            var numberText = secondBreak < 0
                ? state.Substring(firstBreak + 1)
                : state.Substring(firstBreak + 1, secondBreak - firstBreak - 1);
            if (!int.TryParse(numberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out nextId))
            {
                nextId = 1;
                return false;
            }

            if (secondBreak >= 0 && secondBreak + 1 < state.Length)
            {
                ledgerText = state.Substring(secondBreak + 1);
            }

            return nextId > 0;
        }

        private void SetNextTransactionId(int nextId)
        {
            if (_transactions == null) return;
            var safeNextId = Math.Max(1, nextId);
            if (_transactions.RestoreNextTransactionId(safeNextId)) return;
            Debug.LogWarning("[Economy] saved transaction id " + safeNextId
                + " would reuse a committed id; keeping " + _transactions.NextTransactionId + ".");
        }
    }
}

// GameSimTuningAsset.cs — Unity ScriptableObject embedding Zombera.Sim.GameSimTuning for two-way
// JSON sync between Orch's Game tab Tuning Editor and Unity .asset files (zero duplicate constants).

using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using Zombera.Sim;

namespace Zombera.Systems
{
    [CreateAssetMenu(fileName = "GameSimTuning", menuName = "Zombera/Sim/Game Sim Tuning", order = 1)]
    public sealed class GameSimTuningAsset : ScriptableObject
    {
        [SerializeField] private GameSimTuning _tuning = new GameSimTuning();

        public GameSimTuning Tuning
        {
            get
            {
                if (_tuning == null) _tuning = new GameSimTuning();
                return _tuning;
            }
        }

        public string ExportJson()
        {
            Tuning.ClampInPlace();
            return JsonUtility.ToJson(Tuning, true);
        }

        public string ComputeContentHashHex()
        {
            var bytes = Encoding.UTF8.GetBytes(ExportJson());
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(12);
                for (var i = 0; i < 6; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public bool TryApplyJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            var parsed = JsonUtility.FromJson<GameSimTuning>(json);
            if (parsed == null) return false;
            parsed.ClampInPlace();
            _tuning = parsed;
            return true;
        }
    }
}

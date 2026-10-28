// BakedBodyId.cs
// Stable id stamped on a baked civilian and its zombie twin, so a saved death resolves to the same body.

#region

using UnityEngine;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     Identifies a baked civilian body and its zombie twin with the same value ("race_seed").
    /// </summary>
    public sealed class BakedBodyId : MonoBehaviour
    {
        [SerializeField] private string _bodyId;

        public string BodyId => _bodyId;

        /// <summary>Sets the id. Editor/bake use only; runtime code should read <see cref="BodyId" />.</summary>
        public void SetBodyId(string bodyId)
        {
            _bodyId = bodyId;
        }
    }
}

// Construction work contacts on the growing blueprint and the finished foundation.
using System;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotBlueprintBuildSystem
{
    private const int WorkIntervals = 5;
    private GodotConstructionVfx _workEffects;
    private bool _hasWorkEffectsToClear;

    internal void ClearWorkEffects()
    {
        if (!_hasWorkEffectsToClear) return;
        _workEffects.Clear();
        _hasWorkEffectsToClear = false;
    }

    private void ShowProgressStrike(ActiveBuildBlueprint model, float previous, Vector3 playerPos)
    {
        int stage = (int)(model.WorkProgress * WorkIntervals);
        if (stage <= (int)(previous * WorkIntervals)) return;
        ShowWorkEffect(model, playerPos, stage);
    }

    private void ShowWorkEffect(ActiveBuildBlueprint model, Vector3 playerPos, int stage)
    {
        if (_root == null) return;
        var frame = new Basis(Vector3.Up, Mathf.DegToRad(model.YawDeg));
        var outward = frame.Z.Dot(playerPos - model.Position) >= 0f ? frame.Z : -frame.Z;
        var size = model.Recipe.Size;
        bool tower = model.PieceId.Equals("watchtower", StringComparison.OrdinalIgnoreCase);
        bool complete = model.State == BlueprintState.Completed;
        float along = complete ? 0f : stage switch { 1 => -0.33f, 2 => 0.31f, 3 => -0.16f, _ => 0.13f };
        if (tower) along = (stage & 1) == 1 ? -0.42f : 0.42f; // Outer faces of the four support posts.
        float depth = tower ? size.Z * 0.42f + 0.12f : size.Z * 0.5f;
        var contact = model.Position + frame.X * (along * size.X) + outward * depth;
        var ground = _sampleGroundY?.Invoke(contact.X, contact.Z) ?? model.Position.Y;
        _workEffects ??= new GodotConstructionVfx(_root);
        _hasWorkEffectsToClear = true;
        if (complete)
        {
            contact.Y = ground;
            _workEffects.Settle(contact, outward, ground);
            return;
        }

        // Keep strikes below the growing face and within standing reach. Deck work lands on its top edge.
        bool deck = size.Y < 0.4f;
        float height = deck ? size.Y * (0.18f + 0.82f * model.WorkProgress)
            : MathF.Min(1.52f, size.Y * (0.12f + 0.72f * model.WorkProgress));
        contact.Y = MathF.Max(model.Position.Y + height, ground + 0.035f);
        _workEffects.Strike(contact, deck ? Vector3.Up : outward, model.Recipe.UsesMetal, ground);
    }
}

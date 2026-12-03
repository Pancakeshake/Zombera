// Confirmed camp actions use the selected plot, chest hinge and current supply slots.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike;

public sealed partial class GodotPlaytestWorldRenderer
{
    private GodotFarmActionVfx _farmActions;
    private readonly long[] _shownLoot = new long[6];
    private readonly Transfer[] _transfers = new Transfer[4];
    private int _nextTransfer, _activeTransfers;
    private float _lidAge = -1f, _lidStart;
    private Material _chestWood;

    private struct Transfer
    {
        public Node3D Parcel;
        public Vector3 Start;
        public float Age;
        public bool Active;
    }

    public void PresentWatering(long plotId) => PresentFieldAction(plotId, true);
    public void PresentSowing(long plotId) => PresentFieldAction(plotId, false);

    private void PresentFieldAction(long plotId, bool water)
    {
        if (_root?.Visible != true || !_farmNodes.TryGetValue(plotId, out var plot)) return;
        _farmActions ??= new GodotFarmActionVfx(_root);
        _farmActions.Start(plot.Root.Position, water);
    }

    private void RememberContainerContents(List<PlaytestInventoryItemDto> contents)
    {
        for (int i = 0; i < _shownLoot.Length; i++)
            _shownLoot[i] = i < (contents?.Count ?? 0) ? contents[i].InstanceId : 0;
    }

    public void PresentContainerPickup(long instanceId)
    {
        if (_root?.Visible != true || _containerLidPivot == null || instanceId <= 0)
        {
            MarkContainerOpened(true);
            return;
        }
        bool closed = !_containerOpened;
        if (closed)
        {
            _lidAge = 0f;
            _lidStart = _containerLidPivot.Rotation.X;
        }
        MarkContainerOpened(true);
        int slot = Array.IndexOf(_shownLoot, instanceId);
        var start = _containerItems[slot >= 0 ? slot : 0].Position;
        ref var transfer = ref _transfers[_nextTransfer];
        transfer.Parcel ??= MakeParcel(_nextTransfer);
        if (!transfer.Active) _activeTransfers++;
        transfer.Active = true;
        transfer.Start = start;
        transfer.Age = closed ? -.24f : -.04f;
        transfer.Parcel.Visible = false;
        _nextTransfer = (_nextTransfer + 1) % _transfers.Length;
    }

    private void TickCampActions(float dt)
    {
        _farmActions?.Tick(dt);
        if (_lidAge >= 0f) TickLid(dt);
        if (_activeTransfers == 0) return;
        for (int i = 0; i < _transfers.Length; i++)
        {
            ref var transfer = ref _transfers[i];
            if (!transfer.Active) continue;
            transfer.Age += dt;
            if (transfer.Age < 0f) continue;
            if (transfer.Age >= .93f)
            {
                transfer.Parcel.Visible = transfer.Active = false;
                _activeTransfers--;
                continue;
            }
            float t = transfer.Age / .93f;
            float move = Mathf.SmoothStep(0f, 1f, t);
            var end = new Vector3(.30f, .94f, .98f);
            transfer.Parcel.Position = transfer.Start.Lerp(end, move) + Vector3.Up * (.55f * Mathf.Sin(Mathf.Pi*t));
            transfer.Parcel.Rotation = new Vector3(-.24f * move, .55f * move, .09f * Mathf.Sin(Mathf.Pi*t));
            transfer.Parcel.Scale = Vector3.One * MathF.Max(.001f, 1f - Mathf.SmoothStep(.75f, 1f, t));
            transfer.Parcel.Visible = true;
        }
    }

    private void TickLid(float dt)
    {
        _lidAge += dt;
        if (!_containerOpened || _lidAge >= .63f)
        {
            _lidAge = -1f;
            UpdateLootContainerLidPose();
            return;
        }
        float hinge = Mathf.SmoothStep(.045f, .43f, _lidAge);
        float settle = 5f * (1f - Mathf.SmoothStep(.43f, .63f, _lidAge));
        _containerLidPivot.Rotation = new Vector3(Mathf.Lerp(_lidStart, Mathf.DegToRad(-72f-settle), hinge), 0f, 0f);
        _containerClasp.Rotation = new Vector3(Mathf.DegToRad(-62f) * Mathf.SmoothStep(0f, .13f, _lidAge), 0f, 0f);
    }

    private void ClearCampActions()
    {
        _farmActions?.Clear();
        if (_lidAge >= 0f)
        {
            _lidAge = -1f;
            UpdateLootContainerLidPose();
        }
        if (_activeTransfers == 0) return;
        _activeTransfers = 0;
        for (int i = 0; i < _transfers.Length; i++)
        {
            if (!_transfers[i].Active) continue;
            _transfers[i].Active = false;
            _transfers[i].Parcel.Visible = false;
        }
    }

    private void BuildFootlockerShell(Node3D body)
    {
        _chestWood ??= GD.Load<Material>("res://assets/shared_surface_library/Timber/rough_wood/rough_wood_rail.tres");
        _utilitySteel ??= GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Metal/steel_plate/steel_plate_rail.tres");
        AddBox(body, new Vector3(1.18f,.11f,.74f), new Vector3(0,.08f,0), _crateBodyMat);
        foreach (float side in new[] { -1f, 1f })
        {
            AddBox(body, new Vector3(1.16f,.47f,.063f), new Vector3(0,.35f,side*.337f), _chestWood);
            AddBox(body, new Vector3(.069f,.47f,.64f), new Vector3(side*.551f,.35f,0), _chestWood);
            AddBox(body, new Vector3(1.18f,.037f,.068f), new Vector3(0,.595f,side*.337f), _utilitySteel);
            AddBox(body, new Vector3(.075f,.037f,.68f), new Vector3(side*.551f,.595f,0), _utilitySteel);
            AddBox(body, new Vector3(.065f,.48f,.025f), new Vector3(side*.38f,.35f,.375f), _utilitySteel);
        }
    }

    private void BuildFootlockerLid(Node3D lid)
    {
        AddBox(lid, new Vector3(1.18f,.095f,.74f), new Vector3(0,.048f,.37f), _chestWood);
        foreach (float side in new[] { -1f, 1f })
        {
            AddBox(lid, new Vector3(.067f,.022f,.755f), new Vector3(side*.38f,.103f,.37f), _utilitySteel);
            AddBox(lid, new Vector3(.067f,.022f,.72f), new Vector3(side*.38f,-.008f,.37f), _crateTrimMat);
            AddBox(lid, new Vector3(.15f,.06f,.065f), new Vector3(side*.38f,.025f,.015f), _crateTrimMat);
        }
    }

    private Node3D MakeParcel(int slot)
    {
        var parcel = new Node3D { Name=$"CampLootTransfer{slot+1}", Visible=false };
        AddBox(parcel, new Vector3(.27f,.15f,.23f), Vector3.Zero, _crateLootMat);
        AddBox(parcel, new Vector3(.043f,.159f,.235f), new Vector3(-.061f,0,0), _crateBodyMat);
        AddBox(parcel, new Vector3(.043f,.159f,.235f), new Vector3(.061f,0,0), _crateBodyMat);
        AddBox(parcel, new Vector3(.045f,.012f,.065f), new Vector3(.061f,.081f,.024f), _crateTrimMat);
        _containerRoot.AddChild(parcel);
        return parcel;
    }
}

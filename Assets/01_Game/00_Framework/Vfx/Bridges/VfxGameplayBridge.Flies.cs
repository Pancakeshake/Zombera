using System;
using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Core;

namespace Zombera.Vfx.Bridges
{
    public sealed partial class VfxGameplayBridge
    {
        private const string FliesKeyId = "ambient.flies";
        private const int CorpseCapacity = VfxCorpseFliesTable.Capacity;

        private readonly int[] _trackedIds = new int[CorpseCapacity];
        private readonly string[] _trackedUnitIds = new string[CorpseCapacity];
        private readonly GameObject[] _trackedObjects = new GameObject[CorpseCapacity];
        private readonly bool[] _trackedHasObject = new bool[CorpseCapacity];
        private readonly int[] _flyIds = new int[CorpseCapacity];
        private readonly VfxHandle[] _flyHandles = new VfxHandle[CorpseCapacity];

        private int _trackedCount;
        private int _trackedCursor;
        private int _flyCount;
        private int _corpseCounter;
        private VfxKey _fliesKey;
        private bool _fliesKeyCached;
        private bool _cameraRefreshSet;

        private void OnUnitDeath(UnitDeathEvent gameEvent)
        {
            if (!GameplayActive()) return;
            var id = gameEvent.UnitObject != null ? gameEvent.UnitObject.GetInstanceID() : --_corpseCounter;
            if (_flies == null) return;
            _flies.Add(id, gameEvent.Position, Time.time);
            TrackCorpse(id, gameEvent.UnitObject, gameEvent.UnitId);
        }

        /// <summary>A corpse that becomes a zombie sheds its flies: match the dead unit id, ordinals only.</summary>
        private void OnUnitTurned(UnitTurnedEvent gameEvent)
        {
            if (!GameplayActive() || _flies == null) return;
            for (var i = 0; i < _trackedCount; i++)
            {
                if (!string.Equals(_trackedUnitIds[i], gameEvent.DeadUnitId, StringComparison.Ordinal)) continue;
                _flies.MarkGone(_trackedIds[i]);
                return;
            }
        }

        /// <summary>The 4 Hz body: drop dead unit references, then advance the schedule around the cached camera.</summary>
        private void TickGameplay(float now)
        {
            if (_flies == null) return;
            RefreshCamera(now);
            MarkGoneCorpses();
            var cameraPosition = _camera != null ? _camera.transform.position : Vector3.zero;
            _flies.Tick(now, cameraPosition, this);
        }

        private void RefreshCamera(float now)
        {
            if (_cameraRefreshSet && now < _cameraRefreshAt && now >= _cameraRefreshLast) return;
            _camera = Camera.main;
            _cameraRefreshSet = true;
            _cameraRefreshLast = now;
            _cameraRefreshAt = now + CameraRefreshInterval;
        }

        /// <summary>One Unity null check per tracked corpse per tick; a null-at-death object is not tracked.</summary>
        private void MarkGoneCorpses()
        {
            var index = 0;
            while (index < _trackedCount)
            {
                var id = _trackedIds[index];
                if (!_flies.Contains(id))
                {
                    RemoveTracked(index);
                    continue;
                }

                if (_trackedHasObject[index])
                {
                    var unitObject = _trackedObjects[index];
                    if (unitObject == null || !unitObject.activeInHierarchy) _flies.MarkGone(id);
                }

                index++;
            }
        }

        private void TrackCorpse(int id, GameObject unitObject, string unitId)
        {
            for (var i = 0; i < _trackedCount; i++)
            {
                if (_trackedIds[i] != id) continue;
                _trackedUnitIds[i] = unitId;
                _trackedObjects[i] = unitObject;
                _trackedHasObject[i] = unitObject != null;
                return;
            }

            if (_trackedCount >= CorpseCapacity)
            {
                var slot = FirstStaleTracked();
                if (slot < 0)
                {
                    slot = _trackedCursor;
                    _trackedCursor = (_trackedCursor + 1) % CorpseCapacity;
                }

                WriteTracked(slot, id, unitObject, unitId);
                return;
            }

            WriteTracked(_trackedCount, id, unitObject, unitId);
            _trackedCount++;
        }

        private int FirstStaleTracked()
        {
            for (var i = 0; i < _trackedCount; i++)
            {
                if (!_flies.Contains(_trackedIds[i])) return i;
            }

            return -1;
        }

        private void WriteTracked(int index, int id, GameObject unitObject, string unitId)
        {
            _trackedIds[index] = id;
            _trackedUnitIds[index] = unitId;
            _trackedObjects[index] = unitObject;
            _trackedHasObject[index] = unitObject != null;
        }

        private void RemoveTracked(int index)
        {
            _trackedCount--;
            for (var i = index; i < _trackedCount; i++)
            {
                _trackedIds[i] = _trackedIds[i + 1];
                _trackedUnitIds[i] = _trackedUnitIds[i + 1];
                _trackedObjects[i] = _trackedObjects[i + 1];
                _trackedHasObject[i] = _trackedHasObject[i + 1];
            }

            _trackedIds[_trackedCount] = 0;
            _trackedUnitIds[_trackedCount] = null;
            _trackedObjects[_trackedCount] = null;
            _trackedHasObject[_trackedCount] = false;
        }

        private void ClearFlies()
        {
            if (_flies != null) _flies.Clear(this);
            ReleaseAllFlyHandles();
            _trackedCount = 0;
            _trackedCursor = 0;
        }

        void IVfxCorpseFliesSink.Start(int id, Vector3 position)
        {
            if (!_fliesKeyCached)
            {
                if (_director == null) return;
                _fliesKey = _director.Key(FliesKeyId);
                _fliesKeyCached = true;
            }

            var handle = VfxService.Acquire(_fliesKey, position, Quaternion.identity, VfxPriority.Ambient);
            if (!handle.IsValid) return;
            if (_flyCount >= CorpseCapacity || !AmbientVfxFlyBudget.TryReserve())
            {
                VfxService.Release(handle, FlyReleaseFadeSeconds);
                return;
            }

            _flyIds[_flyCount] = id;
            _flyHandles[_flyCount] = handle;
            _flyCount++;
        }

        void IVfxCorpseFliesSink.Stop(int id)
        {
            for (var i = 0; i < _flyCount; i++)
            {
                if (_flyIds[i] != id) continue;
                VfxService.Release(_flyHandles[i], FlyReleaseFadeSeconds);
                AmbientVfxFlyBudget.Release();
                _flyCount--;
                _flyIds[i] = _flyIds[_flyCount];
                _flyHandles[i] = _flyHandles[_flyCount];
                _flyIds[_flyCount] = 0;
                _flyHandles[_flyCount] = default;
                return;
            }
        }

        private void ReleaseAllFlyHandles()
        {
            for (var i = 0; i < _flyCount; i++)
            {
                VfxService.Release(_flyHandles[i], FlyReleaseFadeSeconds);
                AmbientVfxFlyBudget.Release();
                _flyIds[i] = 0;
                _flyHandles[i] = default;
            }

            _flyCount = 0;
        }
    }
}

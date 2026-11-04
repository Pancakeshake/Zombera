using System;
using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>Ambient effect family a World Builder prop feeds.</summary>
    public enum AmbientVfxKind
    {
        Garbage = 0,
        Vent = 1,
        BurningCity = 2
    }

    /// <summary>
    ///     Integer world-tile key carried by the World Builder output. It mirrors WorldTileCoord without making
    ///     Core depend on the City assembly; X/Z are the only fields, so it serializes as plain data.
    /// </summary>
    [Serializable]
    public struct AmbientVfxTileKey : IEquatable<AmbientVfxTileKey>
    {
        [SerializeField] private int _x;
        [SerializeField] private int _z;

        public AmbientVfxTileKey(int x, int z)
        {
            _x = x;
            _z = z;
        }

        public int X => _x;

        public int Z => _z;

        public bool Equals(AmbientVfxTileKey other) => _x == other._x && _z == other._z;

        public override bool Equals(object obj) => obj is AmbientVfxTileKey other && Equals(other);

        public override int GetHashCode() => (_x * 397) ^ _z;

        public override string ToString() => "(" + _x + "," + _z + ")";

        public static bool operator ==(AmbientVfxTileKey left, AmbientVfxTileKey right) => left.Equals(right);

        public static bool operator !=(AmbientVfxTileKey left, AmbientVfxTileKey right) => !left.Equals(right);
    }

    /// <summary>
    ///     One ambient anchor: where the effect sits, which way the prop faces and which family it belongs to.
    ///     No GameObject, Transform or prefab reference is stored, so the list survives serialization and
    ///     streaming without keeping scene objects alive.
    /// </summary>
    [Serializable]
    public struct AmbientVfxAnchor
    {
        [SerializeField] private Vector3 _position;
        [SerializeField] private float _yaw;
        [SerializeField] private AmbientVfxKind _kind;
        [SerializeField] private AmbientVfxTileKey _tileKey;

        public AmbientVfxAnchor(Vector3 position, float yaw, AmbientVfxKind kind, AmbientVfxTileKey tileKey)
        {
            _position = position;
            _yaw = yaw;
            _kind = kind;
            _tileKey = tileKey;
        }

        public Vector3 Position => _position;

        public float Yaw => _yaw;

        public AmbientVfxKind Kind => _kind;

        public AmbientVfxTileKey TileKey => _tileKey;

        public override string ToString() => _kind + "@" + _tileKey + " " + _position;
    }
}

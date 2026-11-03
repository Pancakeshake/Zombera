// Scope: stable prisoner key mirroring Population's future CaptiveRef, with a cheap hash and stable text form.
using System;

namespace Zombera.Prison
{
    /// <summary>Identifies a held person without allocating. Persons keep their id in Lo.</summary>
    public readonly struct PrisonerKey : IEquatable<PrisonerKey>
    {
        /// <summary>What this key refers to.</summary>
        public readonly PrisonerKind Kind;

        /// <summary>High half of a squad member's stable id; zero for persons.</summary>
        public readonly ulong Hi;

        /// <summary>Low half of the stable id, or the person id widened to 64 bits.</summary>
        public readonly ulong Lo;

        /// <summary>Builds a key from its three parts.</summary>
        public PrisonerKey(PrisonerKind kind, ulong hi, ulong lo)
        {
            Kind = kind;
            Hi = hi;
            Lo = lo;
        }

        /// <summary>Builds a person key; the id is widened through uint so negatives stay stable.</summary>
        public static PrisonerKey Person(int personId)
        {
            return new PrisonerKey(PrisonerKind.Person, 0UL, (ulong)(uint)personId);
        }

        /// <inheritdoc />
        public bool Equals(PrisonerKey other)
        {
            return Kind == other.Kind && Hi == other.Hi && Lo == other.Lo;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PrisonerKey other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Kind;
                hash = (hash * 397) ^ Hi.GetHashCode();
                hash = (hash * 397) ^ Lo.GetHashCode();
                return hash;
            }
        }

        /// <summary>Value equality.</summary>
        public static bool operator ==(PrisonerKey left, PrisonerKey right)
        {
            return left.Equals(right);
        }

        /// <summary>Value inequality.</summary>
        public static bool operator !=(PrisonerKey left, PrisonerKey right)
        {
            return !left.Equals(right);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            if (Kind == PrisonerKind.Person)
            {
                return "person:" + Lo.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return "squad:"
                + Hi.ToString("x16", System.Globalization.CultureInfo.InvariantCulture)
                + Lo.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}

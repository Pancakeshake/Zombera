// Fence piece read: world box from BoxCollider or mesh bounds, never Collider.bounds (empty on far pieces).
using UnityEngine;
using Zombera.Traversal;

namespace Zombera.World
{
    /// <summary>
    ///     Reads one placed fence piece into a <see cref="FencePieceInput" />. Geometry comes from
    ///     <see cref="BoxCollider.center" />/<see cref="BoxCollider.size" /> or
    ///     <see cref="MeshFilter.sharedMesh" /> bounds. <see cref="Collider.bounds" /> is never used:
    ///     far-state pieces have their collider disabled and that property is empty for them.
    /// </summary>
    public static class FencePieceInputReader
    {
        private const int MaxNameLevels = 3;
        private const float Epsilon = 1e-5f;

        /// <summary>Fills a piece input from a collider; returns a Kind-only input when the collider is null.</summary>
        public static FencePieceInput Read(Collider piece)
        {
            var input = new FencePieceInput
            {
                Kind = ClassifyFromHierarchy(piece != null ? piece.transform : null)
            };

            if (piece == null)
            {
                return input;
            }

            var pieceTransform = piece.transform;
            if (piece is BoxCollider box)
            {
                ReadBox(box, pieceTransform, ref input);
                return input;
            }

            var filter = piece.GetComponent<MeshFilter>();
            if (filter == null)
            {
                filter = piece.GetComponentInChildren<MeshFilter>(true);
            }

            if (filter != null && filter.sharedMesh != null)
            {
                ReadBounds(filter.sharedMesh.bounds, pieceTransform, ref input);
            }

            return input;
        }

        /// <summary>Climbs the transform hierarchy until a name classifies, checking at most three levels.</summary>
        public static FencePieceKind ClassifyFromHierarchy(Transform piece)
        {
            var current = piece;
            for (var level = 0; level < MaxNameLevels && current != null; level++)
            {
                var kind = FencePieceClassifier.FromName(current.name);
                if (kind != FencePieceKind.Unknown)
                {
                    return kind;
                }

                current = current.parent;
            }

            return FencePieceKind.Unknown;
        }

        private static void ReadBox(BoxCollider box, Transform pieceTransform, ref FencePieceInput input)
        {
            var size = box.size;
            var worldX = pieceTransform.TransformVector(new Vector3(size.x, 0f, 0f));
            var worldY = pieceTransform.TransformVector(new Vector3(0f, size.y, 0f));
            var worldZ = pieceTransform.TransformVector(new Vector3(0f, 0f, size.z));

            input.Center = pieceTransform.TransformPoint(box.center);
            ApplyAxes(worldX, worldY, worldZ, ref input);
        }

        private static void ReadBounds(Bounds bounds, Transform pieceTransform, ref FencePieceInput input)
        {
            var size = bounds.size;
            var worldX = pieceTransform.TransformVector(new Vector3(size.x, 0f, 0f));
            var worldY = pieceTransform.TransformVector(new Vector3(0f, size.y, 0f));
            var worldZ = pieceTransform.TransformVector(new Vector3(0f, 0f, size.z));

            input.Center = pieceTransform.TransformPoint(bounds.center);
            ApplyAxes(worldX, worldY, worldZ, ref input);
        }

        /// <summary>
        ///     Along is the transformed axis with the longest XZ-projected world length; Height is the
        ///     total world Y extent of the box, so a rotated piece still reports a true vertical size.
        /// </summary>
        private static void ApplyAxes(
            Vector3 worldX,
            Vector3 worldY,
            Vector3 worldZ,
            ref FencePieceInput input)
        {
            var planarX = new Vector2(worldX.x, worldX.z);
            var planarY = new Vector2(worldY.x, worldY.z);
            var planarZ = new Vector2(worldZ.x, worldZ.z);

            var longest = planarX;
            if (planarY.sqrMagnitude > longest.sqrMagnitude)
            {
                longest = planarY;
            }

            if (planarZ.sqrMagnitude > longest.sqrMagnitude)
            {
                longest = planarZ;
            }

            input.Length = longest.magnitude;
            input.Along = input.Length > Epsilon
                ? new Vector3(longest.x / input.Length, 0f, longest.y / input.Length)
                : Vector3.forward;
            input.Height = Mathf.Abs(worldX.y) + Mathf.Abs(worldY.y) + Mathf.Abs(worldZ.y);
        }
    }
}

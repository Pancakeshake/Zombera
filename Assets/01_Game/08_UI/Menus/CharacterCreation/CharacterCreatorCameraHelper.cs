using UnityEngine;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Helper for resolving and framing the character preview camera.
    /// </summary>
    public static class CharacterCreatorCameraHelper
    {
        /// <summary>
        ///     Smallest fraction of the subject's size a fit may collapse to.
        /// </summary>
        private const float MinDistanceRatio = 0.05f;

        public static Camera TryResolvePreviewCamera(
            Camera currentCamera, 
            GameObject owner,
            out Camera resolvedCamera)
        {
            if (currentCamera != null && IsCameraInCurrentScene(currentCamera, owner))
            {
                resolvedCamera = currentCamera;
                return resolvedCamera;
            }

            var cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Camera fallbackRenderTextureCamera = null;
            Camera fallbackSceneCamera = null;

            for (var index = 0; index < cameras.Length; index++)
            {
                var candidateCamera = cameras[index];
                if (!IsCameraInCurrentScene(candidateCamera, owner)) continue;

                if (TryAssignNamedPreviewCamera(candidateCamera, out resolvedCamera)) return resolvedCamera;

                TrackPreviewCameraFallbacks(candidateCamera, ref fallbackRenderTextureCamera, ref fallbackSceneCamera);
            }

            resolvedCamera = fallbackRenderTextureCamera ?? fallbackSceneCamera;
            return resolvedCamera;
        }

        public static bool IsCameraInCurrentScene(Camera candidateCamera, GameObject owner)
        {
            return candidateCamera != null && owner != null && candidateCamera.gameObject.scene == owner.scene;
        }

        public static bool TryAssignNamedPreviewCamera(Camera candidateCamera, out Camera assignedCamera)
        {
            assignedCamera = null;
            if (candidateCamera.targetTexture == null) return false;

            var lowerName = candidateCamera.name.ToLowerInvariant();
            var isPreviewNamed = lowerName.Contains("preview") || lowerName.Contains("avatar");
            if (!isPreviewNamed) return false;

            assignedCamera = candidateCamera;
            return true;
        }

        public static void TrackPreviewCameraFallbacks(
            Camera candidateCamera,
            ref Camera fallbackRenderTextureCamera,
            ref Camera fallbackSceneCamera)
        {
            if (candidateCamera.targetTexture != null)
            {
                if (fallbackRenderTextureCamera == null) fallbackRenderTextureCamera = candidateCamera;
                return;
            }

            if (fallbackSceneCamera == null) fallbackSceneCamera = candidateCamera;
        }

        /// <summary>
        ///     Frames <paramref name="previewAvatar" /> inside <paramref name="framingCamera" /> so the whole
        ///     subject fits in both axes, keeping the camera's authored rotation.
        /// </summary>
        /// <remarks>
        ///     The distance is solved by projecting the eight corners of the subject's bounds into the camera's
        ///     local frame and taking the largest distance any corner demands. That handles a pitched camera (the
        ///     authored rig looks slightly down) and both the vertical and horizontal half-FOVs, which a
        ///     height-based estimate cannot do — solving it either crops the feet or wastes the frame's width.
        /// </remarks>
        public static bool TryFitPreviewCamera(
            GameObject previewAvatar,
            Camera framingCamera,
            float previewVerticalCenterBias,
            float previewVerticalPadding,
            float previewHorizontalPadding,
            float minPreviewDistance,
            float maxPreviewDistance,
            float previewDistanceOffset,
            float previewTopPadding,
            float previewBottomPadding)
        {
            if (previewAvatar == null || framingCamera == null) return false;

            if (!TryGetAvatarBounds(previewAvatar, out var bounds)) return false;

            var expandedBounds = ExpandPreviewBounds(bounds, previewTopPadding, previewBottomPadding);

            var target = expandedBounds.center
                         + Vector3.up * (expandedBounds.extents.y * previewVerticalCenterBias);

            var distance = SolveDistanceForBounds(
                framingCamera,
                expandedBounds,
                target,
                previewVerticalPadding,
                previewHorizontalPadding);

            distance = Mathf.Clamp(
                distance + previewDistanceOffset,
                Mathf.Max(0.01f, minPreviewDistance),
                Mathf.Max(minPreviewDistance, maxPreviewDistance));

            framingCamera.transform.position = target - framingCamera.transform.forward * distance;
            return true;
        }

        /// <summary>
        ///     Largest camera distance any corner of <paramref name="expandedBounds" /> requires to stay inside
        ///     the frame, given the camera's current rotation and field of view.
        /// </summary>
        public static float SolveDistanceForBounds(
            Camera framingCamera,
            Bounds expandedBounds,
            Vector3 target,
            float previewVerticalPadding,
            float previewHorizontalPadding)
        {
            var frameRotation = framingCamera.transform.rotation;
            var worldToFrame = Quaternion.Inverse(frameRotation);
            var frameRight = frameRotation * Vector3.right;

            var verticalFovRadians = Mathf.Max(1f, framingCamera.fieldOfView) * Mathf.Deg2Rad;
            var horizontalFovRadians =
                2f * Mathf.Atan(Mathf.Tan(verticalFovRadians * 0.5f) * Mathf.Max(0.1f, ResolveCameraAspect(framingCamera)));

            // The padding is a fraction of the subject's half-extent, so it grows the angular envelope the
            // subject has to fit inside rather than shrinking the frame after the fact.
            var verticalLimit = Mathf.Tan(verticalFovRadians * 0.5f) / (1f + Mathf.Max(0f, previewVerticalPadding));
            var horizontalLimit = Mathf.Tan(horizontalFovRadians * 0.5f) / (1f + Mathf.Max(0f, previewHorizontalPadding));

            var corners = new Vector3[8];
            FillBoundsCorners(expandedBounds, corners);

            var distance = 0f;

            for (var index = 0; index < corners.Length; index++)
            {
                var local = worldToFrame * (corners[index] - target);

                // Unity cameras look down their local -Z axis. A point sits at view depth (distance + local.z)
                // once the camera is pulled back by 'distance', so the constraint for staying inside a half-angle
                // limit is |offset| <= limit * (distance + local.z) for the relevant offset.
                var depthAtRest = local.z;
                var rightOffset = Mathf.Abs(Vector3.Dot(local, frameRight));

                var requiredForVertical = (Mathf.Abs(local.y) / verticalLimit) - depthAtRest;
                var requiredForHorizontal = (rightOffset / horizontalLimit) - depthAtRest;
                var required = Mathf.Max(requiredForVertical, requiredForHorizontal);

                if (required <= 0f) continue;

                if (required > distance) distance = required;
            }

            return Mathf.Max(distance, Mathf.Max(0.01f, expandedBounds.extents.magnitude * MinDistanceRatio));
        }

        private static void FillBoundsCorners(Bounds bounds, Vector3[] corners)
        {
            var center = bounds.center;
            var extents = bounds.extents;

            corners[0] = center + new Vector3(-extents.x, -extents.y, -extents.z);
            corners[1] = center + new Vector3(-extents.x, -extents.y, extents.z);
            corners[2] = center + new Vector3(-extents.x, extents.y, -extents.z);
            corners[3] = center + new Vector3(-extents.x, extents.y, extents.z);
            corners[4] = center + new Vector3(extents.x, -extents.y, -extents.z);
            corners[5] = center + new Vector3(extents.x, -extents.y, extents.z);
            corners[6] = center + new Vector3(extents.x, extents.y, -extents.z);
            corners[7] = center + new Vector3(extents.x, extents.y, extents.z);
        }

        public static Bounds ExpandPreviewBounds(Bounds sourceBounds, float previewTopPadding, float previewBottomPadding)
        {
            var yExtent = sourceBounds.extents.y;
            if (yExtent <= 0.0001f) return sourceBounds;

            var expanded = sourceBounds;
            Vector3 top = new(sourceBounds.center.x, sourceBounds.max.y + yExtent * previewTopPadding,
                sourceBounds.center.z);
            Vector3 bottom = new(sourceBounds.center.x, sourceBounds.min.y - yExtent * previewBottomPadding,
                sourceBounds.center.z);
            expanded.Encapsulate(top);
            expanded.Encapsulate(bottom);
            return expanded;
        }

        public static float ResolveCameraAspect(Camera candidateCamera)
        {
            if (candidateCamera == null) return 16f / 9f;

            if (candidateCamera.targetTexture != null && candidateCamera.targetTexture.height > 0)
                return (float)candidateCamera.targetTexture.width / candidateCamera.targetTexture.height;

            return candidateCamera.aspect > 0.01f
                ? candidateCamera.aspect
                : 16f / 9f;
        }

        public static bool TryGetAvatarBounds(GameObject previewAvatar, out Bounds bounds)
        {
            bounds = default;

            if (previewAvatar == null) return false;

            var renderers = previewAvatar.GetComponentsInChildren<Renderer>(true);
            var hasBounds = false;

            for (var index = 0; index < renderers.Length; index++)
            {
                var candidateRenderer = renderers[index];
                if (candidateRenderer == null || !candidateRenderer.enabled) continue;

                var rendererBounds = candidateRenderer.bounds;
                if (rendererBounds.size.sqrMagnitude <= 0.0001f) continue;

                if (!hasBounds)
                {
                    bounds = rendererBounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(rendererBounds);
                }
            }

            return hasBounds;
        }
    }
}

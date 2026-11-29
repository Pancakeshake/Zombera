using System;
using System.Collections;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Modular;
using Zombera.Inventory;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class PortraitStudioManager
    {
        private IEnumerator SyncRoutine(GameObject sourceRoot, string unitKey)
        {
            if (!ApplySourceProfileToStudio(sourceRoot, "Sync"))
            {
                PortraitRendered?.Invoke(new PortraitStudioRenderResult
                {
                    UnitKey = unitKey,
                    Success = false,
                    Texture = portraitRT,
                    CachedSprite = null
                });
                yield break;
            }

            // One frame lets Unity evaluate SkinnedMeshRenderer bounds & Animator pose cleanly before capture.
            yield return null;

            RefreshEquipmentPreviewVisuals(sourceRoot);

            if (!TryRenderPortraitFrame(out var cachedSprite))
            {
                PortraitRendered?.Invoke(new PortraitStudioRenderResult
                {
                    UnitKey = unitKey,
                    Success = false,
                    Texture = portraitRT,
                    CachedSprite = null
                });
                yield break;
            }

            cachedSprite = BakeAndCachePortrait(unitKey);
            PortraitRendered?.Invoke(new PortraitStudioRenderResult
            {
                UnitKey = unitKey,
                Success = cachedSprite != null,
                Texture = portraitRT,
                CachedSprite = cachedSprite
            });
        }

        private bool ApplySourceProfileToStudio(GameObject sourceRoot, string contextLabel)
        {
            if (sourceRoot == null || EnsureStudioAvatarRoot() == null) return false;

            var report = AppearanceProfileService.TryCaptureProfile(sourceRoot, out var profile);
            if (!report.Success && logGenerationWarnings)
            {
                Debug.LogWarning(
                    $"[PortraitStudioManager] {contextLabel} failed to capture source profile for '{sourceRoot.name}': " +
                    report.ToMultilineString(),
                    sourceRoot);
            }

            var currentRig = studioAvatarRoot.GetComponentInChildren<ModularCharacterRig>(true);
            if (currentRig != null)
                currentRig.ClearAllGarments();

            AppearanceProfileService.TryApplyProfile(studioAvatarRoot, profile, true, true);
            EnsureStudioAvatarLayers();
            return true;
        }

        private void RefreshEquipmentPreviewVisuals(GameObject sourceRoot)
        {
            if (studioAvatarRoot == null || sourceRoot == null) return;

            var rig = studioAvatarRoot.GetComponentInChildren<ModularCharacterRig>(true);
            var targetGo = rig != null ? rig.gameObject : studioAvatarRoot;

            if (_previewAttachments == null || _previewAttachments.gameObject != targetGo)
                _previewAttachments = targetGo.GetComponent<WeaponPreviewAttachments>()
                                      ?? targetGo.AddComponent<WeaponPreviewAttachments>();

            var sourceUnit = sourceRoot.GetComponent<Unit>() ?? sourceRoot.GetComponentInParent<Unit>();
            _previewAttachments.ShowFor(sourceUnit);
        }

        private bool TryRenderPortraitFrame(out Sprite cachedSprite)
        {
            cachedSprite = null;
            if (studioCamera == null || portraitRT == null || studioAvatarRoot == null) return false;

            AlignCameraToHead();
            EnsureStudioAvatarLayers();

            var wasEnabled = studioCamera.enabled;
            studioCamera.enabled = true;
            studioCamera.Render();
            studioCamera.enabled = wasEnabled;

            return HasVisibleStudioRenderers();
        }

        public void RenderOnce()
        {
            TryRenderPortraitFrame(out _);
        }

        public string CapturePortraitFromUnitRoot(GameObject unitRoot)
        {
            if (unitRoot == null || EnsureStudioAvatarRoot() == null)
                return CapturePortraitToBase64();

            var unitKey = ResolveUnitKey(unitRoot);
            if (TryGetCachedPortrait(unitKey, out var cachedSprite) && cachedSprite != null && cachedSprite.texture != null)
                return EncodeTextureToBase64(cachedSprite.texture);

            ApplySourceProfileToStudio(unitRoot, "Save capture");
            TryRenderPortraitFrame(out _);
            return CapturePortraitToBase64();
        }

        private static string EncodeTextureToBase64(Texture texture)
        {
            if (texture == null) return null;

            var source = texture as Texture2D;
            if (source == null) return null;

            var bytes = source.EncodeToPNG();
            return bytes == null || bytes.Length == 0 ? null : Convert.ToBase64String(bytes);
        }

        public string CapturePortraitToBase64()
        {
            if (portraitRT == null) return null;

            TryRenderPortraitFrame(out _);

            RenderTexture.active = portraitRT;
            var texture = new Texture2D(portraitRT.width, portraitRT.height, TextureFormat.RGBA32, false);
            texture.ReadPixels(new Rect(0, 0, portraitRT.width, portraitRT.height), 0, 0);
            texture.Apply();
            RenderTexture.active = null;

            var bytes = texture.EncodeToPNG();

            if (Application.isPlaying) Destroy(texture);
            else DestroyImmediate(texture);

            return bytes == null || bytes.Length == 0 ? null : Convert.ToBase64String(bytes);
        }

        private Sprite BakeAndCachePortrait(string unitKey)
        {
            if (portraitRT == null || string.IsNullOrWhiteSpace(unitKey)) return null;

            if (_textureCacheByUnitKey.TryGetValue(unitKey, out var existingTexture) && existingTexture != null)
            {
                if (Application.isPlaying) Destroy(existingTexture);
                else DestroyImmediate(existingTexture);
            }

            if (_spriteCacheByUnitKey.TryGetValue(unitKey, out var existingSprite) && existingSprite != null)
                _spriteCacheByUnitKey.Remove(unitKey);

            RenderTexture.active = portraitRT;
            var bakedTexture = new Texture2D(portraitRT.width, portraitRT.height, TextureFormat.RGBA32, false);
            bakedTexture.ReadPixels(new Rect(0, 0, portraitRT.width, portraitRT.height), 0, 0);
            bakedTexture.Apply();
            RenderTexture.active = null;

            var sprite = Sprite.Create(
                bakedTexture,
                new Rect(0, 0, bakedTexture.width, bakedTexture.height),
                new Vector2(0.5f, 0.5f),
                100f);

            _textureCacheByUnitKey[unitKey] = bakedTexture;
            _spriteCacheByUnitKey[unitKey] = sprite;
            return sprite;
        }

        private static string ResolveUnitKey(GameObject unitRoot)
        {
            if (unitRoot == null) return string.Empty;

            var unit = unitRoot.GetComponent<Unit>() ?? unitRoot.GetComponentInChildren<Unit>();
            if (unit != null && !string.IsNullOrWhiteSpace(unit.UnitId))
                return unit.UnitId;

            return unitRoot.GetHashCode().ToString();
        }

        private void ConfigureStudioCameraCullingMask()
        {
            if (studioCamera == null) return;

            var mask = 0;
            if (studioAvatarRoot != null)
                mask |= 1 << studioAvatarRoot.layer;

            mask |= 1 << LayerMask.NameToLayer("Default");
            if (mask == 0)
                mask = ~0;

            studioCamera.cullingMask = mask;
        }

        private void EnsureStudioAvatarLayers()
        {
            if (studioAvatarRoot == null) return;

            ModularCharacterRig.SetLayerRecursively(studioAvatarRoot, studioAvatarRoot.layer);
            ConfigureStudioCameraCullingMask();
        }

        private bool HasVisibleStudioRenderers()
        {
            if (studioAvatarRoot == null) return false;

            var renderers = studioAvatarRoot.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || !renderer.enabled) continue;
                if (renderer.bounds.size.sqrMagnitude > 0.0001f)
                    return true;
            }

            return false;
        }

        private void AlignCameraToHead()
        {
            if (studioCamera == null || studioAvatarRoot == null) return;

            var avatarRoot = studioAvatarRoot.transform;
            var head = PortraitStudioFramingUtility.FindHeadTransform(avatarRoot);
            var headPosition = head != null
                ? head.position
                : portraitAnchor != null
                    ? portraitAnchor.position
                    : avatarRoot.position + Vector3.up * 1.6f;

            var forward = ResolvePortraitForward(head, avatarRoot);

            var lookPosition = headPosition + Vector3.up * headshotLookOffset;
            var cameraPosition = headPosition + Vector3.up * headshotVerticalOffset + forward * headshotDistance;

            var camTransform = studioCamera.transform;
            camTransform.position = cameraPosition;
            camTransform.rotation = Quaternion.LookRotation(lookPosition - cameraPosition, Vector3.up);
            studioCamera.fieldOfView = headshotFieldOfView;
        }

        private static Vector3 ResolvePortraitForward(Transform head, Transform unitRoot)
        {
            if (unitRoot != null)
            {
                var rootForward = Vector3.ProjectOnPlane(unitRoot.forward, Vector3.up);
                if (rootForward.sqrMagnitude > 0.0001f)
                    return rootForward.normalized;
            }

            if (head != null)
            {
                var headForward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                if (headForward.sqrMagnitude > 0.0001f)
                    return -headForward.normalized;
            }

            return Vector3.forward;
        }
    }

    internal static class PortraitStudioFramingUtility
    {
        public static Transform FindHeadTransform(Transform root)
        {
            if (root == null) return null;

            var animator = root.GetComponentInChildren<Animator>();
            if (animator != null && animator.isHuman)
            {
                var headBone = animator.GetBoneTransform(HumanBodyBones.Head);
                if (headBone != null) return headBone;
            }

            var all = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
            {
                var child = all[i];
                var childName = child.name;
                if (string.IsNullOrEmpty(childName)) continue;

                var lowerName = childName.ToLowerInvariant();
                if (lowerName.Contains("head") || lowerName.Contains("face"))
                    return child;
            }

            return root;
        }
    }
}

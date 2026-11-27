#region

using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
using UnityEngine.UI;
using Zombera.Core;
using Zombera.UI.Menus.CharacterCreation;
#if UNITY_EDITOR
using UnityEditor;
#endif
using Random = UnityEngine.Random;

#endregion

namespace Zombera.UI.Menus
{
    public sealed partial class CharacterCreatorController
    {
        /// <summary>
        ///     Upper bound for either edge of the runtime preview texture.
        /// </summary>
        private const int MaxPreviewTextureEdge = 4096;

        private void ApplyHighResolutionPreviewTextureForSelector()
        {
            if (!useHighResolutionPreviewTexture) return;

            if (!TryResolvePreviewRenderTarget(out var previewCamera, out var currentTexture)) return;

            if (previewCamera == null) return;

            if (_originalPreviewTexture == null)
                _originalPreviewTexture = currentTexture != null
                    ? currentTexture
                    : previewCamera.targetTexture;

            var targetWidth = Mathf.Max(256, highResolutionPreviewWidth);
            var targetHeight = Mathf.Max(256, highResolutionPreviewHeight);

            if (TryResolvePreviewPanelAspect(out var panelAspect))
                ResolvePreviewPixelSize(targetWidth, targetHeight, panelAspect, out targetWidth, out targetHeight);

            var needsRecreate = _highResolutionPreviewTexture == null ||
                                _highResolutionPreviewTexture.width != targetWidth ||
                                _highResolutionPreviewTexture.height != targetHeight;

            if (needsRecreate)
            {
                ReleaseHighResolutionPreviewTexture();
                _highResolutionPreviewTexture =
                    CreateHighResolutionPreviewTexture(targetWidth, targetHeight, _originalPreviewTexture);
            }

            if (_highResolutionPreviewTexture == null) return;

            // THE PREVIEW IS DRAWN OVER THE PANEL, SO THE CAMERA MUST CLEAR TO NOTHING.
            //
            // The RawImage is a full-screen graphic and the avatar is composited onto the panel's own artwork, which
            // only works while the render texture has an alpha channel with holes in it. The camera this selector
            // resolves is not always the one that was authored for the preview: in play mode the local-scene search
            // finds Preview_Camera, whose clear colour is rgb(0.05, 0.05, 0.05) at ALPHA 1 - so the high-resolution
            // texture came out opaque, every transparent pixel became that near-black, and the panel behind it
            // disappeared. Measured: the corner of RT_Preview_HighResRuntime read (13,13,13,255), and 13/255 is 0.05.
            _previewRenderCamera = previewCamera;
            EnsureTransparentClear(_previewRenderCamera);
            _previewRenderCamera.targetTexture = _highResolutionPreviewTexture;

            if (creatorRefs.previewDisplay != null)
                creatorRefs.previewDisplay.texture = _highResolutionPreviewTexture;

            // The texture's aspect defines the camera's horizontal field of view, so the fit solved before the
            // swap no longer holds. Ask for framing passes once the panel has been laid out.
            if (creatorRefs.customizationController != null)
                creatorRefs.customizationController.RequestPreviewRefit();
        }


        private void RestorePreviewTextureForSelector()
        {
            if (_previewRenderCamera != null) _previewRenderCamera.targetTexture = _originalPreviewTexture;

            if (creatorRefs.previewDisplay != null && _originalPreviewTexture != null)
                creatorRefs.previewDisplay.texture = _originalPreviewTexture;

            ReleaseHighResolutionPreviewTexture();
            _previewRenderCamera = null;
            _originalPreviewTexture = null;
        }


        private void ReleaseHighResolutionPreviewTexture()
        {
            if (_highResolutionPreviewTexture == null) return;

            if (_highResolutionPreviewTexture.IsCreated()) _highResolutionPreviewTexture.Release();

            if (Application.isPlaying)
                Destroy(_highResolutionPreviewTexture);
            else
                DestroyImmediate(_highResolutionPreviewTexture);

            _highResolutionPreviewTexture = null;
        }


        /// <summary>
        ///     True when the preview display reports the aspect ratio its render texture should use.
        /// </summary>
        private bool TryResolvePreviewPanelAspect(out float aspect)
        {
            aspect = 1f;

            var customization = creatorRefs != null ? creatorRefs.customizationController : null;
            if (customization == null || !customization.HasMeasurablePreviewDisplaySize) return false;

            aspect = customization.PreviewPanelAspect;
            return aspect > 0.05f;
        }


        /// <summary>
        ///     Picks render texture dimensions that match the preview panel's aspect while staying close to the
        ///     authored pixel count. A square texture shown in a wider panel is stretched, which squashes the
        ///     avatar horizontally.
        /// </summary>
        private static void ResolvePreviewPixelSize(
            int baseWidth,
            int baseHeight,
            float panelAspect,
            out int width,
            out int height)
        {
            var pixelBudget = (float)baseWidth * baseHeight;
            var targetHeight = Mathf.Sqrt(pixelBudget / panelAspect);

            width = Mathf.Clamp(Mathf.RoundToInt(targetHeight * panelAspect), 256, MaxPreviewTextureEdge);
            height = Mathf.Clamp(Mathf.RoundToInt(targetHeight), 256, MaxPreviewTextureEdge);
        }


        /// <summary>
        ///     Makes a preview camera clear to nothing rather than to a colour.
        /// </summary>
        /// <remarks>
        ///     THE ALPHA IS THE WHOLE POINT, so the colour is kept and only its alpha is zeroed - a preview camera that
        ///     was deliberately given a tint keeps it, and <c>UMAPreviewCamera</c> (already authored as
        ///     <c>rgb(0.192, 0.302, 0.475)</c> at alpha 0) is left exactly as it was found.
        ///     <para>
        ///         <c>Nothing</c> is treated as acceptable because it also leaves the texture transparent, but anything
        ///         that clears to a colour - <c>Skybox</c>, <c>Depth</c> - is switched to a solid clear first, since
        ///         neither of those gives the alpha channel holes to begin with.
        ///     </para>
        /// </remarks>
        private static void EnsureTransparentClear(Camera camera)
        {
            if (camera == null) return;

            if (camera.clearFlags != CameraClearFlags.SolidColor && camera.clearFlags != CameraClearFlags.Nothing)
                camera.clearFlags = CameraClearFlags.SolidColor;

            var background = camera.backgroundColor;
            if (background.a > 0f)
                camera.backgroundColor = new Color(background.r, background.g, background.b, 0f);
        }


        private RenderTexture CreateHighResolutionPreviewTexture(int width, int height, RenderTexture sourceTexture)        {
            var descriptor = sourceTexture != null
                ? sourceTexture.descriptor
                : new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24);

            descriptor.width = width;
            descriptor.height = height;
            descriptor.msaaSamples = Mathf.Clamp(highResolutionPreviewMsaa, 1, 8);
            descriptor.useMipMap = false;
            descriptor.autoGenerateMips = false;

            var texture = new RenderTexture(descriptor)
            {
                name = "RT_Preview_HighResRuntime",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };

            texture.Create();
            return texture;
        }


        private bool TryResolvePreviewRenderTarget(out Camera previewCamera, out RenderTexture texture)
        {
            previewCamera = null;
            texture = creatorRefs.previewDisplay != null
                ? creatorRefs.previewDisplay.texture as RenderTexture
                : null;

            var cameras = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            var localSceneHandle = gameObject.scene.handle;
            if (TryResolveLocalPreviewRenderTarget(cameras, localSceneHandle, texture, out previewCamera,
                    out var localTexture))
            {
                texture = localTexture;
                return true;
            }

            if (texture != null
                && TryFindTextureMatchInOtherScenes(cameras, localSceneHandle, texture, out previewCamera))
                return true;

            if (!TryResolveGlobalPreviewFallback(cameras, localSceneHandle, out previewCamera, out var globalTexture))
                return false;

            texture = globalTexture;
            return true;
        }


        private static bool TryResolveLocalPreviewRenderTarget(
            Camera[] cameras,
            UnityEngine.SceneManagement.SceneHandle localSceneHandle,
            RenderTexture requestedTexture,
            out Camera previewCamera,
            out RenderTexture resolvedTexture)
        {
            previewCamera = null;
            resolvedTexture = requestedTexture;

            if (requestedTexture != null
                && TryFindTextureMatchInScene(cameras, localSceneHandle, requestedTexture, out previewCamera))
                return true;

            if (!TryFindNamedOrFallbackCameraInScene(cameras, localSceneHandle, out previewCamera))
                return false;

            resolvedTexture = previewCamera.targetTexture;
            return true;
        }


        private static bool TryFindTextureMatchInScene(
            Camera[] cameras,
            UnityEngine.SceneManagement.SceneHandle sceneHandle,
            RenderTexture texture,
            out Camera matchingCamera)
        {
            matchingCamera = null;

            for (var i = 0; i < cameras.Length; i++)
            {
                var candidate = cameras[i];
                if (candidate == null || candidate.gameObject.scene.handle != sceneHandle) continue;

                if (candidate.targetTexture != texture) continue;

                matchingCamera = candidate;
                return true;
            }

            return false;
        }


        private static bool TryFindNamedOrFallbackCameraInScene(Camera[] cameras, UnityEngine.SceneManagement.SceneHandle sceneHandle,
            out Camera resolvedCamera)
        {
            resolvedCamera = null;

            for (var i = 0; i < cameras.Length; i++)
            {
                var candidate = cameras[i];
                if (candidate == null || candidate.gameObject.scene.handle != sceneHandle) continue;

                if (candidate.targetTexture == null) continue;

                if (IsPreviewNamedCamera(candidate))
                {
                    resolvedCamera = candidate;
                    return true;
                }

                if (resolvedCamera == null) resolvedCamera = candidate;
            }

            return resolvedCamera != null;
        }


        private static bool TryFindTextureMatchInOtherScenes(
            Camera[] cameras,
            UnityEngine.SceneManagement.SceneHandle localSceneHandle,
            RenderTexture texture,
            out Camera matchingCamera)
        {
            matchingCamera = null;

            for (var i = 0; i < cameras.Length; i++)
            {
                var candidate = cameras[i];
                if (candidate == null || candidate.gameObject.scene.handle == localSceneHandle) continue;

                if (candidate.targetTexture != texture) continue;

                matchingCamera = candidate;
                return true;
            }

            return false;
        }


        private static bool TryResolveGlobalPreviewFallback(Camera[] cameras, UnityEngine.SceneManagement.SceneHandle localSceneHandle,
            out Camera previewCamera, out RenderTexture texture)
        {
            previewCamera = null;
            texture = null;

            Camera previewNamedFallback = null;
            Camera activeFallback = null;
            Camera anyFallback = null;

            for (var i = 0; i < cameras.Length; i++)
            {
                var candidate = cameras[i];
                if (candidate == null || candidate.gameObject.scene.handle == localSceneHandle) continue;

                if (candidate.targetTexture == null) continue;

                var isPreviewNamed = IsPreviewNamedCamera(candidate);
                if (isPreviewNamed && candidate.gameObject.activeInHierarchy)
                {
                    previewCamera = candidate;
                    texture = candidate.targetTexture;
                    return true;
                }

                if (isPreviewNamed && previewNamedFallback == null)
                    previewNamedFallback = candidate;

                if (candidate.gameObject.activeInHierarchy && activeFallback == null)
                    activeFallback = candidate;

                if (anyFallback == null)
                    anyFallback = candidate;
            }

            var resolvedFallback = previewNamedFallback ?? activeFallback ?? anyFallback;
            if (resolvedFallback == null) return false;

            previewCamera = resolvedFallback;
            texture = resolvedFallback.targetTexture;
            return true;
        }


        private static bool IsPreviewNamedCamera(Camera camera)
        {
            var lowerName = camera.name.ToLowerInvariant();
            return lowerName.Contains("preview") || lowerName.Contains("avatar");
        }
    }
}

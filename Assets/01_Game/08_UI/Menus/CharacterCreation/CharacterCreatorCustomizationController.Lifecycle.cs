using System;
using UnityEngine;

namespace Zombera.UI.Menus.CharacterCreation
{
    public sealed partial class CharacterCreatorCustomizationController
    {
        private void LateUpdate()
        {
            if (!Application.isPlaying || !fitPreviewCameraToAvatar || _remainingAutoFramePasses <= 0) return;

            _remainingAutoFramePasses--;
            FitPreviewCameraNow();
        }

        public void Initialize(GameObject avatar)
        {
            SetPreviewAvatar(avatar);

            if (EnableRuntimeCustomizationUi)
            {
                EnsureSliderArtBound();

                BuildOrResolveRuntimeUi();
                BindUiEvents();
            }

            if (!_isInitialized) _isInitialized = true;

            ApplySavedProfile();
        }

        public void SetPreviewAvatar(GameObject avatar)
        {
            _previewAvatar = avatar;

            TryResolvePreviewCamera();
            RequestAutoFramePasses();
        }

        public void SetUiInteractionSfxCallback(Action callback)
        {
            _uiInteractionSfxCallback = callback;
            if (_sliderUiInteractionSfxCallback == null) _sliderUiInteractionSfxCallback = callback;
        }

        public void SetSliderUiInteractionSfxCallback(Action callback)
        {
            _sliderUiInteractionSfxCallback = callback ?? _uiInteractionSfxCallback;
        }
    }
}

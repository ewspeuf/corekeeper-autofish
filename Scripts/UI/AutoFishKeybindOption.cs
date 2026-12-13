using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimpleAutoFish
{
    internal sealed class AutoFishKeybindOption : AutoFishOptionBase
    {
        private static readonly KeyCode[] BindableKeys = BuildBindableKeys();
        private static AutoFishKeybindOption _activeCapture;
        private static int _inputBlockUntilFrame = -1;

        private Func<KeyCode> _getter;
        private Action<KeyCode> _setter;
        private bool _isListening;
        private int _listenStartFrame = -1;
        private int _suppressActivateUntilFrame = -1;
        private string _lastDisplay;

        internal static bool IsCapturingInput =>
            (_activeCapture != null && _activeCapture._isListening)
            || Time.frameCount <= _inputBlockUntilFrame;

        internal static void CancelActiveCapture()
        {
            if (_activeCapture != null)
            {
                _activeCapture.StopListening(suppressMenuInput: false);
            }
            _activeCapture = null;
            _inputBlockUntilFrame = -1;
        }

        internal void Configure(Func<KeyCode> getter, Action<KeyCode> setter)
        {
            _getter = getter;
            _setter = setter;
            RefreshValueText();
        }

        public override bool CanBeDeselected()
        {
            return !_isListening && base.CanBeDeselected();
        }

        public override void OnActivated()
        {
            base.OnActivated();
            if (_isListening || Time.frameCount <= _suppressActivateUntilFrame)
                return;

            StartListening();
        }

        public override bool OnSkimLeft()
        {
            return _isListening;
        }

        public override bool OnSkimRight()
        {
            return _isListening;
        }

        public override void OnRightClicked(bool mod1, bool mod2)
        {
            if (_isListening)
            {
                StopListening(suppressMenuInput: true);
                return;
            }

            if (Time.frameCount <= _suppressActivateUntilFrame)
                return;

            // Right-clicking clears the keybind to Disabled.
            if (_setter != null)
            {
                _setter(KeyCode.None);
                RefreshValueText();
            }
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (_isListening)
            {
                StopListening(suppressMenuInput: false);
            }
        }

        protected override void Update()
        {
            base.Update();

            if (!_isListening || Time.frameCount <= _listenStartFrame)
                return;

            if (Input.GetKeyDown(KeyCode.Escape)
                || Input.GetKeyDown(KeyCode.Mouse0)
                || Input.GetKeyDown(KeyCode.Mouse1))
            {
                StopListening(suppressMenuInput: true);
                return;
            }

            for (int i = 0; i < BindableKeys.Length; i++)
            {
                KeyCode key = BindableKeys[i];
                if (Input.GetKeyDown(key))
                {
                    if (_setter != null)
                    {
                        _setter(key);
                    }
                    StopListening(suppressMenuInput: true);
                    return;
                }
            }
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (_isListening || _getter == null)
                return;

            string current = AutoFishMenu.FormatKeyCode(_getter());
            if (_lastDisplay != current)
            {
                RefreshValueText();
            }
        }

        private void StartListening()
        {
            if (_activeCapture != null && _activeCapture != this)
            {
                _activeCapture.StopListening(suppressMenuInput: false);
            }

            _isListening = true;
            _listenStartFrame = Time.frameCount;
            _activeCapture = this;
            RefreshValueText();
        }

        private void StopListening(bool suppressMenuInput)
        {
            _isListening = false;
            if (_activeCapture == this)
            {
                _activeCapture = null;
            }

            if (suppressMenuInput)
            {
                _inputBlockUntilFrame = Time.frameCount + 2;
                _suppressActivateUntilFrame = Time.frameCount + 2;
            }

            RefreshValueText();
        }

        public override void RefreshValueText()
        {
            if (valueText == null)
                return;

            string display = _isListening
                ? "Press a key..."
                : (_getter != null ? AutoFishMenu.FormatKeyCode(_getter()) : string.Empty);

            _lastDisplay = display;
            valueText.localize = false;
            valueText.Render(display, false, true, true);
        }

        private static KeyCode[] BuildBindableKeys()
        {
            List<KeyCode> list = new List<KeyCode>();
            Array allValues = Enum.GetValues(typeof(KeyCode));
            HashSet<int> seen = new HashSet<int>();

            for (int i = 0; i < allValues.Length; i++)
            {
                KeyCode key = (KeyCode)allValues.GetValue(i);
                int code = (int)key;

                if (key == KeyCode.None || key == KeyCode.Escape || key == KeyCode.Mouse0 || key == KeyCode.Mouse1)
                    continue;

                if (!seen.Add(code))
                    continue;

                // All keyboard keys (8..319), extra mouse buttons (Mouse2..Mouse6), and generic controller buttons (JoystickButton0..19).
                bool isKeyboard = code >= (int)KeyCode.Backspace && code <= (int)KeyCode.Menu;
                bool isExtraMouse = key >= KeyCode.Mouse2 && key <= KeyCode.Mouse6;
                bool isJoystick = key >= KeyCode.JoystickButton0 && key <= KeyCode.JoystickButton19;

                if (isKeyboard || isExtraMouse || isJoystick)
                {
                    list.Add(key);
                }
            }

            return list.ToArray();
        }
    }
}

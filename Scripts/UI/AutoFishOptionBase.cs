using System;

namespace SimpleAutoFish
{
    internal abstract class AutoFishOptionBase : RadicalMenuOption
    {
        public abstract void RefreshValueText();

        public override void OnParentMenuActivation()
        {
            base.OnParentMenuActivation();
            RefreshValueText();
        }
    }

    internal sealed class AutoFishToggleOption : AutoFishOptionBase
    {
        private Func<bool> _getter;
        private Action<bool> _setter;
        private bool _hasLast;
        private bool _lastValue;

        internal void Configure(Func<bool> getter, Action<bool> setter)
        {
            _getter = getter;
            _setter = setter;
            RefreshValueText();
        }

        public override bool IsOn()
        {
            return _getter != null && _getter();
        }

        public override void OnActivated()
        {
            base.OnActivated();
            Toggle();
        }

        public override bool OnSkimRight()
        {
            Toggle();
            return true;
        }

        public override bool OnSkimLeft()
        {
            Toggle();
            return true;
        }

        public override void OnRightClicked(bool mod1, bool mod2)
        {
            Toggle();
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (_getter == null)
                return;

            bool current = _getter();
            if (!_hasLast || _lastValue != current)
            {
                RefreshValueText();
            }
        }

        private void Toggle()
        {
            if (_getter == null || _setter == null)
                return;

            _setter(!_getter());
            RefreshValueText();
        }

        public override void RefreshValueText()
        {
            if (_getter == null || valueText == null)
                return;

            bool val = _getter();
            _lastValue = val;
            _hasLast = true;
            valueText.localize = true;
            valueText.Render(val ? "on" : "off", false, true, true);
        }
    }

    internal sealed class AutoFishCycleOption : AutoFishOptionBase
    {
        private Func<string> _displayGetter;
        private Action<int> _stepper;
        private string _lastDisplay;

        internal void Configure(Func<string> displayGetter, Action<int> stepper)
        {
            _displayGetter = displayGetter;
            _stepper = stepper;
            RefreshValueText();
        }

        public override void OnActivated()
        {
            base.OnActivated();
            Step(1);
        }

        public override bool OnSkimRight()
        {
            Step(1);
            return true;
        }

        public override bool OnSkimLeft()
        {
            Step(-1);
            return true;
        }

        public override void OnRightClicked(bool mod1, bool mod2)
        {
            Step(-1);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (_displayGetter == null)
                return;

            string current = _displayGetter();
            if (_lastDisplay != current)
            {
                RefreshValueText();
            }
        }

        private void Step(int delta)
        {
            if (_stepper == null)
                return;

            _stepper(delta);
            RefreshValueText();
        }

        public override void RefreshValueText()
        {
            if (_displayGetter == null || valueText == null)
                return;

            string display = _displayGetter();
            _lastDisplay = display;
            valueText.localize = false;
            valueText.Render(display, false, true, true);
        }
    }
}

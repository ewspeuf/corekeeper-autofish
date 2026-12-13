using System.Collections.Generic;

namespace SimpleAutoFish
{
    internal sealed class AutoFishResetOption : AutoFishOptionBase
    {
        public override void RefreshValueText()
        {
        }

        public override void OnActivated()
        {
            base.OnActivated();

            if (Manager.menu == null || Manager.menu.centerPopUpText == null)
            {
                AutoFishOptions.ResetToDefaults();
                return;
            }

            Manager.menu.centerPopUpText.StartNewDisplaySequence(
                "Reset AutoFish settings to defaults?",
                null,
                menuInputCooldown: true,
                fadeTime: 0f,
                staticTime: 1.5f,
                useUnscaledTime: true,
                yPosition: 0f,
                textBackgroundAlpha: 1f,
                localize: false,
                TextManager.FontFace.boldMedium,
                response =>
                {
                    if (response.IsCancel)
                        return;

                    AutoFishOptions.ResetToDefaults();
                },
                options: new List<string> { "cancelDialogue", "yes" },
                minWidth: 10f,
                backgroundAlpha: 0.9f,
                pauseGame: false);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Logging;

namespace typebeat.Game.Screens.Play
{
    public abstract partial class Player
    {
        partial void playAllPerfectRecipe(ref bool handled)
        {
            // A single channel keeps the delayed hits together when the player screen changes.
            const string path = "Completion/recipe-allperfect";
            var sample = completionAudio.Samples.Get(path);
            if (sample == null)
            {
                Logger.Log($"[CompletionSFX] Missing {path}. Using the standard impact.");
                return;
            }

            sample.Play();
            handled = true;
            Logger.Log($"[CompletionSFX] Play requested for {path}.");
        }
    }
}

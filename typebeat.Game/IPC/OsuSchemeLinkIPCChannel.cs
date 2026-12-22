// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using osu.Framework.Platform;
using typebeat.Game.Online;

namespace typebeat.Game.IPC
{
    public class OsuSchemeLinkIPCChannel : IpcChannel<OsuSchemeLinkMessage>
    {
        private readonly ILinkHandler? linkHandler;

        public OsuSchemeLinkIPCChannel(IIpcHost host, ILinkHandler? linkHandler = null)
            : base(host)
        {
            this.linkHandler = linkHandler;

            MessageReceived += msg =>
            {
                Debug.Assert(linkHandler != null);
                linkHandler.HandleLink(msg.Link);
                return null;
            };
        }

        /// <summary>
        /// Whether an argument or a dropped path is a link for the game. The scheme alone decides: the OS hands
        /// over whatever follows <c>typebeat:</c>, with slashes after it or not, and what is not taken for a
        /// link is imported as a file (<c>typebeat:x/../../a.osz</c> is a path too).
        /// </summary>
        public static bool IsLink(string arg) => arg.StartsWith("typebeat:", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Whether a command line is a link for the game, which its first argument alone decides. The
        /// rest is then not read at all: the OS starts the game as <c>"exe" "%1"</c>, so a link with a
        /// quote in it arrives as several arguments, and what follows the link must not be taken for
        /// files to import (a path on someone else's share, say).
        /// </summary>
        public static bool IsLinkCommandLine(string[] args)
            => args.Length > 0 && IsLink(args[0]);

        public async Task HandleLinkAsync(string url)
        {
            if (linkHandler == null)
            {
                await SendMessageAsync(new OsuSchemeLinkMessage(url)).ConfigureAwait(false);
                return;
            }

            linkHandler.HandleLink(url);
        }
    }

    public class OsuSchemeLinkMessage
    {
        public string Link { get; }

        public OsuSchemeLinkMessage(string link)
        {
            Link = link;
        }
    }
}

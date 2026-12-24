// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using typebeat.Game.Online;
using typebeat.Game.Online.API;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Signing in, refreshing the sign-in and registering send each field of their form once, also when the first try got no
    /// answer in time. A form with the fields doubled is refused, which ended the sign-in.
    /// </summary>
    [TestFixture]
    public class SignInFormTest
    {
        [Test]
        public void TestRefresh() => check(root => auth(root).AuthenticateWithRefresh("refresh"));

        [Test]
        public void TestSignIn() => check(root => auth(root).AuthenticateWithLogin("player", "password"));

        [Test]
        public void TestRegistration() => check(root => new RegistrationRequest
        {
            Url = $"{root}/users",
            Method = HttpMethod.Post,
            AllowInsecureRequests = true,
            Username = "player",
            Email = "player@example.com",
            Password = "password",
        }.Perform());

        private static OAuth auth(string root) => new OAuth("1", "secret", new EndpointConfiguration { APIUrl = root });

        private static void check(Action<string> send)
        {
            using var server = new TimingOutServer();

            try
            {
                send(server.Root);
            }
            catch (WebException)
            {
                // the time out, which the caller shows or tries again after.
            }

            Assert.That(server.Forms, Is.Not.Empty);

            foreach (string[] fields in server.Forms)
                Assert.That(fields, Is.Unique);

            Assert.That(server.Forms, Has.Count.EqualTo(1));
        }

        /// <summary>
        /// Answers every request with a gateway timeout, which the framework treats like an answer that never came, and keeps the
        /// names of the form fields it was sent.
        /// </summary>
        private sealed class TimingOutServer : IDisposable
        {
            public readonly List<string[]> Forms = new List<string[]>();

            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);

            public string Root { get; }

            public TimingOutServer()
            {
                listener.Start();
                Root = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

                new Thread(serve) { IsBackground = true }.Start();
            }

            private void serve()
            {
                try
                {
                    while (true)
                    {
                        using var client = listener.AcceptTcpClient();
                        using var stream = client.GetStream();

                        // one char per byte, so that the content length counts chars.
                        var reader = new StreamReader(stream, Encoding.Latin1);

                        int length = 0;
                        string? header;

                        while (!string.IsNullOrEmpty(header = reader.ReadLine()))
                        {
                            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                length = int.Parse(header["Content-Length:".Length..]);
                        }

                        char[] body = new char[length];
                        reader.ReadBlock(body, 0, length);

                        Forms.Add(Regex.Matches(new string(body), "form-data; name=\"?([^\"\r\n]+)").Select(m => m.Groups[1].Value).ToArray());

                        stream.Write("HTTP/1.1 504 Gateway Timeout\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8);
                    }
                }
                catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException)
                {
                }
            }

            public void Dispose() => listener.Stop();
        }
    }
}

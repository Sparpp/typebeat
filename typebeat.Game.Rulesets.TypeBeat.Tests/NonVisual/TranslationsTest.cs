// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using NUnit.Framework;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Every language the settings offer has the interface text the resources package holds in English, with the same
    /// placeholders. A placeholder missing or added in one language would show the wrong thing, or fail, in that language only.
    /// </summary>
    [TestFixture]
    public class TranslationsTest
    {
        private const string resources_assembly = @"typebeat.Game.Resources";

        [OneTimeSetUp]
        public void LoadResourcesAssembly()
        {
            // The store finds its assembly among the ALREADY LOADED ones (the game has loaded it by
            // the time a culture is read); a test process has not, so load it by name.
            Assembly.Load(resources_assembly);
        }

        [Test]
        public void EveryOfferedLanguageIsCompleteWithTheSamePlaceholders()
        {
            var resources = Assembly.Load(resources_assembly);
            var problems = new List<string>();
            int compared = 0;

            foreach (string ns in ourNamespaces())
            {
                var manager = new ResourceManager(ns, resources);
                ResourceSet? english;

                try
                {
                    english = manager.GetResourceSet(CultureInfo.InvariantCulture, true, true);
                }
                catch (MissingManifestResourceException)
                {
                    // a class added since the package was last published: English until then.
                    continue;
                }

                foreach (var language in Enum.GetValues<Language>())
                {
                    if (language == Language.en || language.ToString() == @"debug")
                        continue;

                    string code = language.ToCultureCode();
                    ResourceSet? translated = null;

                    // zh-TW reads the zh-Hant text, its parent. The invariant culture is the English itself, so it does not count.
                    for (var culture = new CultureInfo(code); translated == null && culture.Name.Length > 0; culture = culture.Parent)
                        translated = manager.GetResourceSet(culture, true, false);

                    foreach (DictionaryEntry entry in english!)
                    {
                        string key = (string)entry.Key;
                        string? text = translated?.GetString(key);

                        compared++;

                        if (string.IsNullOrEmpty(text))
                            problems.Add($@"{code} {ns}:{key} is missing");
                        else if (!text.Split('|').All(form => placeholders(form).SetEquals(placeholders(((string)entry.Value!).Split('|')[0]))))
                            problems.Add($@"{code} {ns}:{key} has other placeholders: {text}");
                    }
                }
            }

            Assert.That(compared, Is.GreaterThan(0), "no text could be read, so nothing was checked");
            Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems.Take(50)));
        }

        private static HashSet<string> placeholders(string text) => Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).ToHashSet();

        /// <summary>
        /// The resource namespaces our own <c>*Strings</c> classes read from, taken from their
        /// <c>prefix</c> constants so a newly added class is scanned without touching this test.
        /// </summary>
        private static List<string> ourNamespaces()
        {
            return typeof(FirstRunSetupOverlayStrings).Assembly.GetTypes().Concat(typeof(WebCommonStrings).Assembly.GetTypes())
                                                      .Where(t => t.Namespace?.StartsWith(@"typebeat.Game.Localisation", StringComparison.Ordinal) == true
                                                                  || t.Namespace?.StartsWith(@"typebeat.Game.Resources.Localisation", StringComparison.Ordinal) == true)
                                                      .Select(t => t.GetField(@"prefix", BindingFlags.NonPublic | BindingFlags.Static))
                                                      .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
                                                      .Select(f => (string)f!.GetRawConstantValue()!)
                                                      .Distinct()
                                                      .OrderBy(n => n, StringComparer.Ordinal)
                                                      .ToList();
        }
    }
}

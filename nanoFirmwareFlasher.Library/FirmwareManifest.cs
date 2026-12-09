// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Text.Json;

namespace nanoFramework.Tools.FirmwareFlasher
{
    /// <summary>
    /// The kind of bootloader a firmware package is built for.
    /// </summary>
    internal enum BootloaderKind
    {
        /// <summary>
        /// The package doesn't say (package without the <c>bootloader</c> object).
        /// </summary>
        Unknown = 0,

        /// <summary>
        /// There's no bootloader (ESP32, TI SimpleLink).
        /// </summary>
        None,

        /// <summary>
        /// nanoBooter.
        /// </summary>
        NanoBooter,

        /// <summary>
        /// nanoMCUboot.
        /// </summary>
        NanoMcuboot,
    }

    /// <summary>
    /// The <c>bootloader</c> object of the <c>native_assemblies.json</c> in a nanoCLR firmware package.
    /// </summary>
    internal sealed class BootloaderInfo
    {
        public BootloaderKind Kind { get; set; }

        /// <summary>
        /// The bootloader version built together with the CLR of the package: the known-good one. Can be <see langword="null"/>.
        /// </summary>
        public string Version { get; set; }

        /// <summary>
        /// The oldest bootloader the CLR of the package is known to work with. <see langword="null"/> when there's no known lower bound.
        /// </summary>
        public string MinVersion { get; set; }
    }

    /// <summary>
    /// The metadata of a nanoCLR firmware package, from its <c>native_assemblies.json</c>.
    /// </summary>
    /// <remarks>
    /// Packages without the <c>bootloader</c> object are v1 packages: one combined package per target.
    /// </remarks>
    internal sealed class FirmwareManifest
    {
        internal const string FileName = "native_assemblies.json";

        /// <summary>
        /// The target the package is built for.
        /// </summary>
        public string Target { get; set; }

        /// <summary>
        /// The nanoCLR image version (<c>x.y.z.h</c>) the package carries.
        /// </summary>
        public string NanoClrVersion { get; set; }

        /// <summary>
        /// Bootloader details. <see langword="null"/> for a v1 package.
        /// </summary>
        public BootloaderInfo Bootloader { get; set; }

        /// <summary>
        /// <see langword="true"/> when the package has bootloader details (per-image packaging, v2).
        /// </summary>
        public bool IsPerImagePackage => Bootloader is not null;

        /// <summary>
        /// Reads the manifest in <paramref name="directory"/>.
        /// </summary>
        /// <returns>The manifest, or <see langword="null"/> if there's none or it can't be read.</returns>
        public static FirmwareManifest TryLoad(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return null;
            }

            string path = Path.Combine(directory, FileName);

            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Parses the content of a <c>native_assemblies.json</c>.
        /// </summary>
        /// <returns>The manifest, or <see langword="null"/> if it isn't valid JSON.</returns>
        public static FirmwareManifest Parse(string json)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

                JsonElement root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                BootloaderInfo bootloader = null;

                if (TryGetProperty(root, "bootloader", out JsonElement boot) && boot.ValueKind == JsonValueKind.Object)
                {
                    string kind = GetString(boot, "kind");

                    bootloader = new BootloaderInfo
                    {
                        Kind = ParseKind(kind),
                        Version = NullIfEmpty(GetString(boot, "version")),
                        MinVersion = NullIfEmpty(GetString(boot, "minVersion")),
                    };
                }

                return new FirmwareManifest
                {
                    Target = GetString(root, "target"),
                    NanoClrVersion = NullIfEmpty(GetString(root, "nanoCLRVersion")),
                    Bootloader = bootloader,
                };
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static BootloaderKind ParseKind(string kind)
        {
            if (string.Equals(kind, "nanoBooter", StringComparison.OrdinalIgnoreCase))
            {
                return BootloaderKind.NanoBooter;
            }

            if (string.Equals(kind, "nanoMCUboot", StringComparison.OrdinalIgnoreCase))
            {
                return BootloaderKind.NanoMcuboot;
            }

            if (string.Equals(kind, "none", StringComparison.OrdinalIgnoreCase))
            {
                return BootloaderKind.None;
            }

            return BootloaderKind.Unknown;
        }

        private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
        {
            // the pipeline writes camelCase; be lenient about case
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;

                    return true;
                }
            }

            value = default;

            return false;
        }

        private static string GetString(JsonElement element, string name) =>
            TryGetProperty(element, name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private static string NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }
}

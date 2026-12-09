// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace nanoFramework.Tools.FirmwareFlasher
{
    /// <summary>
    /// A bootloader package (<c>&lt;Target&gt;-nanoBooter</c> or <c>&lt;Target&gt;-nanoMCUboot</c>), versioned after the bootloader image.
    /// </summary>
    internal class BootloaderFirmware : FirmwarePackage
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="BootloaderFirmware"/> class.
        /// </summary>
        /// <param name="targetName">Name of the target the bootloader is for, without any suffix.</param>
        /// <param name="kind">The bootloader.</param>
        /// <param name="version">Version of the bootloader package. <see langword="null"/> or empty for the latest one.</param>
        /// <param name="preview"><see langword="true"/> to use the preview repository.</param>
        public BootloaderFirmware(
            string targetName,
            BootloaderKind kind,
            string version,
            bool preview)
            : base(
                FirmwareUpdatePlan.GetBootloaderPackageName(targetName, kind),
                string.Equals(version, "latest", System.StringComparison.OrdinalIgnoreCase) ? null : version,
                preview)
        {
            Kind = kind;
        }

        /// <summary>
        /// The bootloader of the package.
        /// </summary>
        public BootloaderKind Kind { get; }

        /// <summary>
        /// The bootloader image in HEX format, <see langword="null"/> if the package doesn't have it.
        /// </summary>
        public string BootloaderHexFile { get; private set; }

        /// <summary>
        /// The address the bootloader starts at, from the HEX file.
        /// </summary>
        public uint BootloaderStartAddress { get; private set; }

        /// <summary>
        /// Gets the package (from the firmware archive, the cache or Cloudsmith) and checks that it carries the bootloader.
        /// </summary>
        internal async Task<ExitCodes> DownloadBootloaderAsync(string archiveDirectoryPath)
        {
            ExitCodes result = await DownloadAndExtractAsync(archiveDirectoryPath);

            if (result != ExitCodes.OK)
            {
                return result;
            }

            string imageName = Kind == BootloaderKind.NanoMcuboot ? "nanoMCUboot.hex" : "nanoBooter.hex";

            BootloaderHexFile = Directory.EnumerateFiles(LocationPath, imageName).FirstOrDefault();

            if (BootloaderHexFile is null)
            {
                OutputWriter.ForegroundColor = System.ConsoleColor.Red;
                OutputWriter.WriteLine($"The package doesn't have {imageName}.");
                OutputWriter.ForegroundColor = System.ConsoleColor.White;

                return ExitCodes.E9007;
            }

            BootloaderStartAddress = GetStartAddress(BootloaderHexFile);

            return ExitCodes.OK;
        }
    }
}

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Threading.Tasks;

namespace nanoFramework.Tools.FirmwareFlasher.Mcuboot
{
    /// <summary>
    /// Firmware package of an MCUboot target, from which only the signed nanoCLR image is used to update a device.
    /// </summary>
    internal class McubootFirmware : FirmwarePackage
    {
        // MCUboot builds of nanoCLR are published already signed, as nanoCLR.signed.bin
        internal const string SignedClrFileName = "nanoCLR.signed.bin";

        // packages published before that carry the signed image as nanoCLR.bin
        private const string LegacySignedClrFileName = "nanoCLR.bin";

        public McubootFirmware(
            string targetName,
            string fwVersion,
            bool preview)
            : base(
                 targetName,
                 fwVersion,
                 preview)
        {
        }

        /// <summary>
        /// The signed nanoCLR image, as checked. Upload these bytes: the file in the cache is shared
        /// with other processes and can change.
        /// </summary>
        internal byte[] SignedClrImage { get; private set; }

        /// <summary>
        /// SHA-256 of <see cref="SignedClrImage"/>.
        /// </summary>
        internal byte[] SignedClrHash { get; private set; }

        /// <summary>
        /// Gets the package (from the firmware archive, the cache or Cloudsmith) and checks that it carries a signed image.
        /// </summary>
        /// <param name="archiveDirectoryPath">Path to the firmware archive, or <see langword="null"/> to not use one.</param>
        internal async Task<ExitCodes> DownloadSignedClrAsync(string archiveDirectoryPath)
        {
            ExitCodes result = await DownloadAndExtractAsync(archiveDirectoryPath);

            if (result != ExitCodes.OK)
            {
                return result;
            }

            // a package for a device with nanoBooter has a nanoCLR.bin too, which isn't a signed image
            if (Manifest?.Bootloader?.Kind == BootloaderKind.NanoBooter)
            {
                OutputWriter.ForegroundColor = ConsoleColor.Red;
                OutputWriter.WriteLine("This firmware is for devices with nanoBooter, not MCUboot. A one time update through JTAG/SWD or DFU is required to change the bootloader.");
                OutputWriter.ForegroundColor = ConsoleColor.White;

                return ExitCodes.E10035;
            }

            string clrPath = Path.Combine(LocationPath, SignedClrFileName);

            if (!File.Exists(clrPath))
            {
                clrPath = Path.Combine(LocationPath, LegacySignedClrFileName);
            }

            if (!File.Exists(clrPath))
            {
                return ExitCodes.E10029;
            }

            byte[] image = File.ReadAllBytes(clrPath);

            if (!McubootImageManager.TryGetImageHash(image, out byte[] hash))
            {
                return ExitCodes.E10029;
            }

            // catch a damaged package now, before the device is touched
            if (!McubootImageManager.IsImageHashValid(image, hash))
            {
                return ExitCodes.E10025;
            }

            SignedClrImage = image;
            SignedClrHash = hash;

            return ExitCodes.OK;
        }
    }
}

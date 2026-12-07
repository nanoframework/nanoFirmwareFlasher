// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using McuImageSigner;

namespace nanoFramework.Tools.FirmwareFlasher.Mcuboot
{
    /// <summary>
    /// Manages MCUboot image signing, key management and validation.
    /// </summary>
    public class McubootImageManager
    {
        // MCUboot image header: first 32 bytes, little-endian multi-byte fields.
        // Offset 0-3:  magic (0x96f3b83d LE)
        // Offset 8-9:  hdr_size (uint16 LE)
        // Offset 12-15: img_size (uint32 LE)
        // Offset 20:   version.major (uint8)
        // Offset 21:   version.minor (uint8)
        // Offset 22-23: version.revision (uint16 LE)
        // Offset 24-27: version.build_num (uint32 LE)
        private const uint McubootMagic = 0x96f3b83d;
        private const int HeaderBytesNeeded = 32;

        // TLV area, which follows the payload at hdr_size + img_size:
        //   info header: magic (uint16 LE), total length including the header (uint16 LE)
        //   entries:     type (uint16 LE), length (uint16 LE), value
        // unprotected TLV area
        private const ushort TlvInfoMagic = 0x6907;
        // protected TLV area
        private const ushort TlvInfoMagicProtected = 0x6908;
        private const ushort TlvSha256 = 0x10;
        private const int TlvHeaderSize = 4;
        private const int Sha256Size = 32;

        private readonly string _signingKeyPath;
        private readonly int _slotSize;
        private readonly int _headerSize;
        private readonly int _writeAlignment;

        /// <summary>Verbosity level for output messages.</summary>
        public VerbosityLevel Verbosity { get; set; }

        /// <summary>
        /// Initializes a new instance with the given signing parameters.
        /// </summary>
        /// <param name="signingKeyPath">Path to the PEM signing key.</param>
        /// <param name="slotSize">MCUboot slot size in bytes.</param>
        /// <param name="headerSize">MCUboot header size (default 0x200).</param>
        /// <param name="writeAlignment">Flash write alignment (default 4).</param>
        public McubootImageManager(
            string signingKeyPath,
            int slotSize,
            int headerSize = 0x200,
            int writeAlignment = 4)
        {
            _signingKeyPath = signingKeyPath ?? throw new ArgumentNullException(nameof(signingKeyPath));
            _slotSize = slotSize;
            _headerSize = headerSize;
            _writeAlignment = writeAlignment;
        }

        /// <summary>
        /// Signs a raw binary, producing a signed image suitable for MCUboot.
        /// </summary>
        /// <param name="inputBinPath">Path to the unsigned nanoCLR binary.</param>
        /// <param name="outputBinPath">Path for the signed output image.</param>
        /// <param name="version">Semantic version string (e.g., "1.12.0.45").</param>
        public ExitCodes SignImage(
            string inputBinPath,
            string outputBinPath,
            string version)
        {
            if (inputBinPath is null)
            {
                throw new ArgumentNullException(nameof(inputBinPath));
            }

            if (outputBinPath is null)
            {
                throw new ArgumentNullException(nameof(outputBinPath));
            }

            if (version is null)
            {
                throw new ArgumentNullException(nameof(version));
            }

            string keyPath = GetFullPath(_signingKeyPath, "signing key");
            inputBinPath = GetFullPath(inputBinPath, "image");
            outputBinPath = GetFullPath(outputBinPath, "signed image");

            try
            {
                var options = new ImageSigningOptions
                {
                    Version = ImageVersion.Parse(FormatImageVersion(version)),
                    HeaderSize = _headerSize,
                    SlotSize = _slotSize,
                    Align = _writeAlignment,
                    PadHeader = true,
                };

                using SigningKey key = LoadSigningKey(keyPath);

                byte[] signedImage = ImageSigner.Sign(File.ReadAllBytes(inputBinPath), options, key);

                File.WriteAllBytes(outputBinPath, signedImage);
            }
            catch (Exception ex) when (IsExpectedFailure(ex))
            {
                NanoTelemetry.TrackException(ex, "mcubootSign");
                WriteError($"image signing failed: {ex.Message}");

                return ExitCodes.E10002;
            }

            WriteSuccess($"Signed image written to '{outputBinPath}'.");

            return ExitCodes.OK;
        }

        /// <summary>
        /// Validates a signed image: checks MCUboot header magic, version, fit within slot.
        /// </summary>
        /// <param name="signedImagePath">Path to the signed binary image.</param>
        /// <returns><see cref="McubootImageInfo"/> with parsed header details; <c>IsValid</c> is false on any failure.</returns>
        public McubootImageInfo ValidateImage(string signedImagePath)
        {
            if (signedImagePath is null)
            {
                throw new ArgumentNullException(nameof(signedImagePath));
            }

            var info = new McubootImageInfo();

            try
            {
                byte[] header = new byte[HeaderBytesNeeded];
                using FileStream fs = File.OpenRead(signedImagePath);
                int read = fs.Read(header, 0, header.Length);

                if (read < HeaderBytesNeeded)
                {
                    return info;
                }

                uint magic = BitConverter.ToUInt32(header, 0);
                info.HeaderMagic = magic;

                if (magic != McubootMagic)
                {
                    // IsValid remains false
                    return info;
                }

                info.HeaderSize = BitConverter.ToUInt16(header, 8);
                info.ImageSize = BitConverter.ToUInt32(header, 12);

                byte major = header[20];
                byte minor = header[21];
                ushort revision = BitConverter.ToUInt16(header, 22);
                uint buildNum = BitConverter.ToUInt32(header, 24);
                info.Version = $"{major}.{minor}.{revision}.{buildNum}";

                info.IsValid = (ulong)info.HeaderSize + info.ImageSize <= (ulong)_slotSize;
            }
            catch
            {
                info.IsValid = false;
            }

            return info;
        }

        /// <summary>
        /// Checks an image against the hash read from it with <see cref="TryGetImageHash"/>.
        /// </summary>
        /// <returns><see langword="true"/> if the header, payload and protected TLVs have that SHA-256.</returns>
        internal static bool IsImageHashValid(
            byte[] signedImageBytes,
            byte[] hash)
        {
            long hashedSize = (long)BitConverter.ToUInt16(signedImageBytes, 8)
                + BitConverter.ToUInt32(signedImageBytes, 12)
                + BitConverter.ToUInt16(signedImageBytes, 10);

            if (hashedSize > signedImageBytes.Length)
            {
                return false;
            }

            using SHA256 sha = SHA256.Create();

            return sha.ComputeHash(signedImageBytes, 0, (int)hashedSize).SequenceEqual(hash);
        }

        /// <summary>
        /// Reads the SHA-256 image hash out of a signed MCUboot image.
        /// </summary>
        /// <remarks>
        /// This is the hash mcumgr identifies an image by, so it is what
        /// <see cref="McumgrClient.SetImageStateAsync"/> needs to mark an uploaded image
        /// pending. Reading it from the file avoids a round trip to query the device.
        /// </remarks>
        /// <param name="signedImageBytes">Complete signed image, header through TLV area.</param>
        /// <param name="hash">The 32-byte hash, or <see langword="null"/> if it was not found.</param>
        /// <returns><see langword="true"/> if a SHA-256 TLV was present.</returns>
        public static bool TryGetImageHash(
            byte[] signedImageBytes,
            out byte[] hash)
        {
            hash = null;

            if (signedImageBytes is null || signedImageBytes.Length < HeaderBytesNeeded)
            {
                return false;
            }

            if (BitConverter.ToUInt32(signedImageBytes, 0) != McubootMagic)
            {
                return false;
            }

            ushort headerSize = BitConverter.ToUInt16(signedImageBytes, 8);
            uint imageSize = BitConverter.ToUInt32(signedImageBytes, 12);

            long offset = (long)headerSize + imageSize;

            // Walk the TLV areas: a protected area, if present, precedes the unprotected one.
            while (offset + TlvHeaderSize <= signedImageBytes.Length)
            {
                ushort infoMagic = BitConverter.ToUInt16(signedImageBytes, (int)offset);
                ushort infoLength = BitConverter.ToUInt16(signedImageBytes, (int)offset + 2);

                if (infoMagic != TlvInfoMagic && infoMagic != TlvInfoMagicProtected)
                {
                    return false;
                }

                if (infoLength < TlvHeaderSize || offset + infoLength > signedImageBytes.Length)
                {
                    return false;
                }

                long areaEnd = offset + infoLength;
                long entry = offset + TlvHeaderSize;

                while (entry + TlvHeaderSize <= areaEnd)
                {
                    ushort type = BitConverter.ToUInt16(signedImageBytes, (int)entry);
                    ushort length = BitConverter.ToUInt16(signedImageBytes, (int)entry + 2);
                    long value = entry + TlvHeaderSize;

                    if (value + length > areaEnd)
                    {
                        return false;
                    }

                    if (type == TlvSha256 && length == Sha256Size)
                    {
                        hash = new byte[Sha256Size];
                        Array.Copy(signedImageBytes, value, hash, 0, Sha256Size);

                        return true;
                    }

                    entry = value + length;
                }

                // The hash lives in the unprotected area, so only a protected area is worth
                // stepping over; anything else means we are done.
                if (infoMagic != TlvInfoMagicProtected)
                {
                    return false;
                }

                offset = areaEnd;
            }

            return false;
        }

        /// <summary>
        /// Generates a new ECDSA P-256 signing key pair.
        /// </summary>
        /// <param name="outputKeyPath">Path for the generated PEM key file. An existing file is never overwritten.</param>
        public ExitCodes GenerateSigningKey(string outputKeyPath)
        {
            if (outputKeyPath is null)
            {
                throw new ArgumentNullException(nameof(outputKeyPath));
            }

            outputKeyPath = GetFullPath(outputKeyPath, "signing key");

            try
            {
                if (File.Exists(outputKeyPath))
                {
                    WriteError($"'{outputKeyPath}' already exists. Signing keys are never overwritten.");

                    return ExitCodes.E10004;
                }

                using SigningKey key = SigningKey.Generate(KeyType.EcdsaP256);

                WriteNewPrivateFile(outputKeyPath, key.ExportPrivateKeyPem());
            }
            catch (Exception ex) when (IsExpectedFailure(ex))
            {
                NanoTelemetry.TrackException(ex, "mcubootKeyGenerate");
                WriteError($"key generation failed: {ex.Message}");

                return ExitCodes.E10004;
            }

            WriteSuccess($"Signing key written to '{outputKeyPath}'.");

            return ExitCodes.OK;
        }

        /// <summary>
        /// Extracts the public key from a signing key in C source format.
        /// </summary>
        /// <param name="signingKeyPath">Path to the PEM signing key.</param>
        /// <param name="outputCSourcePath">Path for the generated C source file.</param>
        public ExitCodes ExtractPublicKey(
            string signingKeyPath,
            string outputCSourcePath)
        {
            if (signingKeyPath is null)
            {
                throw new ArgumentNullException(nameof(signingKeyPath));
            }

            if (outputCSourcePath is null)
            {
                throw new ArgumentNullException(nameof(outputCSourcePath));
            }

            signingKeyPath = GetFullPath(signingKeyPath, "signing key");
            outputCSourcePath = GetFullPath(outputCSourcePath, "public key output");

            try
            {
                using SigningKey key = LoadSigningKey(signingKeyPath);

                File.WriteAllText(outputCSourcePath, key.ToCSource());
            }
            catch (Exception ex) when (IsExpectedFailure(ex))
            {
                NanoTelemetry.TrackException(ex, "mcubootGetPublicKey");
                WriteError($"public key extraction failed: {ex.Message}");

                return ExitCodes.E10004;
            }

            WriteSuccess($"Public key C source written to '{outputCSourcePath}'.");

            return ExitCodes.OK;
        }

        /// <summary>
        /// Converts a dotted-quad version string to the MCUboot format:
        /// "major.minor.revision+build" (build number separated by '+').
        /// </summary>
        /// <param name="dotQuadVersion">Version string like "1.12.0.45".</param>
        /// <returns>Version string like "1.12.0+45".</returns>
        internal static string FormatImageVersion(string dotQuadVersion)
        {
            // Replace all dots with '+', then restore the first two back to dots.
            // "1.12.0.45" → "1+12+0+45" → "1.12.0+45"
            var chars = dotQuadVersion.Replace('.', '+').ToCharArray();
            int replaced = 0;

            for (int i = 0; i < chars.Length && replaced < 2; i++)
            {
                if (chars[i] == '+')
                {
                    chars[i] = '.';
                    replaced++;
                }
            }

            return new string(chars);
        }

        // Only unencrypted ECDSA P-256 keys: it's what the nanoFramework bootloader accepts.
        private static SigningKey LoadSigningKey(string path)
        {
            const string encryptedKeyMessage = "Encrypted signing keys are not supported.";

            string pem = File.ReadAllText(path);

            // legacy OpenSSL encryption
            if (pem.Contains("Proc-Type:"))
            {
                throw new McuImageException(encryptedKeyMessage);
            }

            // the passphrase callback is only invoked for an encrypted key
            SigningKey key = SigningKey.FromPem(pem, () => throw new McuImageException(encryptedKeyMessage));

            if (key.Type != KeyType.EcdsaP256)
            {
                key.Dispose();

                throw new McuImageException("Unsupported signing key type. Only ECDSA P-256 keys are supported.");
            }

            return key;
        }

        // Creates the file, failing if it exists; on Unix only the current user can access it.
        private static void WriteNewPrivateFile(
            string path,
            string content)
        {
#if NET
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
            };

            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using var writer = new StreamWriter(path, new UTF8Encoding(false), options);
#else
            using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
#endif
            writer.Write(content);
        }

        private static bool IsExpectedFailure(Exception ex) =>
            ex is McuImageException or IOException or UnauthorizedAccessException;

        private static void WriteError(string message)
        {
            OutputWriter.ForegroundColor = ConsoleColor.Red;
            OutputWriter.WriteLine($"** ERROR: {message}");
            OutputWriter.ForegroundColor = ConsoleColor.White;
        }

        private void WriteSuccess(string message)
        {
            if (Verbosity >= VerbosityLevel.Normal)
            {
                OutputWriter.ForegroundColor = ConsoleColor.Green;
                OutputWriter.WriteLine(message);
                OutputWriter.ForegroundColor = ConsoleColor.White;
            }
        }

        /// <summary>
        /// Normalises a path given by the user, rejecting malformed ones.
        /// </summary>
        private static string GetFullPath(
            string path,
            string description)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new McubootImageException($"Invalid {description} path: '{path}'.", ex);
            }
        }
    }
}

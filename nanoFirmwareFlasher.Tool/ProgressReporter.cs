// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace nanoFramework.Tools.FirmwareFlasher
{
    /// <summary>
    /// Reports progress as JSON, one object per line on stdout, for tools that run nanoff (<c>progress json</c>).
    /// While active, everything meant for people goes to stderr. All methods do nothing when not active.
    /// </summary>
    internal static class ProgressReporter
    {
        private const int SchemaVersion = 1;

        private static readonly object s_lock = new();

        private static TextWriter s_json;
        private static string s_stage;
        private static int s_percent;
        private static string s_serialPort;
        private static string s_errorMessage;

        internal static bool Enabled => s_json != null;

        internal static void Start()
        {
            s_json = Console.Out;
            s_stage = null;
            s_percent = -1;
            s_serialPort = null;
            s_errorMessage = null;

            Console.SetOut(Console.Error);
        }

        internal static void Stage(string stage, string target = null)
        {
            s_stage = stage;
            s_percent = -1;

            Write("stage", ("stage", stage), ("target", target));
        }

        internal static void Upload(int percent, long bytesSent, long totalBytes)
        {
            // one line per percentage point is plenty
            if (percent == s_percent)
            {
                return;
            }

            s_percent = percent;

            Write("progress", ("stage", s_stage), ("percent", percent), ("bytesSent", bytesSent), ("totalBytes", totalBytes));
        }

        internal static void Message(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Write("progress", ("stage", s_stage), ("message", message));
            }
        }

        /// <summary>
        /// Handler for the messages of the debug library, or <see langword="null"/> when not active.
        /// </summary>
        internal static IProgress<string> DeployMessages() => Enabled ? new MessageProgress() : null;

        /// <summary>
        /// Port in use: the requested one, or the one the device was found at in serial recovery.
        /// </summary>
        internal static void SerialPort(string serialPort) => s_serialPort = serialPort;

        /// <summary>
        /// Details of a failure, reported with the result.
        /// </summary>
        internal static void Error(string message) => s_errorMessage = message;

        /// <summary>
        /// Writes the result, which is always the last line, and gives stdout back.
        /// </summary>
        internal static void Complete(ExitCodes exitCode, string extraMessage)
        {
            if (!Enabled)
            {
                return;
            }

            string message = extraMessage ?? s_errorMessage;

            if (message is null && exitCode != ExitCodes.OK)
            {
                message = typeof(ExitCodes).GetField(exitCode.ToString())?.GetCustomAttribute<DisplayAttribute>()?.Name;
            }

            Write(
                "result",
                ("exitCode", (int)exitCode),
                ("code", exitCode.ToString()),
                ("message", message ?? string.Empty),
                ("serialPort", s_serialPort));

            Console.SetOut(s_json);
            s_json = null;
        }

        private static void Write(string eventName, params (string Name, object Value)[] fields)
        {
            if (!Enabled)
            {
                return;
            }

            var line = new Dictionary<string, object>
            {
                ["v"] = SchemaVersion,
                ["event"] = eventName,
            };

            foreach ((string name, object value) in fields)
            {
                if (value != null)
                {
                    line[name] = value;
                }
            }

            lock (s_lock)
            {
                s_json.WriteLine(JsonSerializer.Serialize(line));
                s_json.Flush();
            }
        }

        private sealed class MessageProgress : IProgress<string>
        {
            public void Report(string value) => Message(value);
        }
    }
}

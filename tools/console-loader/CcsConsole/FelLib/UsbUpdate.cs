// Classic Cart Studio console engine: the USB update mode's handshake (the two questions that ask an Allwinner boot ROM in its USB
// update mode to switch to recovery mode, FEL).
// Derived in part from FelLib by Team Shinkansen (https://github.com/TeamShinkansen/FelLib), commit
// 3f118ca2881537215f0bd9a011aa8b1c0a0eeea7: file FelLib/Fel.cs, its SendBurnHandshake, UsbUpdateProbe and UsbUpdateEnterFel (the
// question, its 32-byte reply, its 13-byte status, the checks of the status and the expected replies), and files
// FelLib/UMassBbb/CommandBlockWrapper.cs and FelLib/UMassBbb/CommandStatusWrapper.cs (the layout of the question and of the status).
// Pinned source: https://github.com/TeamShinkansen/FelLib/blob/3f118ca2881537215f0bd9a011aa8b1c0a0eeea7/FelLib/Fel.cs
//                https://github.com/TeamShinkansen/FelLib/blob/3f118ca2881537215f0bd9a011aa8b1c0a0eeea7/FelLib/UMassBbb/CommandBlockWrapper.cs
//                https://github.com/TeamShinkansen/FelLib/blob/3f118ca2881537215f0bd9a011aa8b1c0a0eeea7/FelLib/UMassBbb/CommandStatusWrapper.cs
// That portion is licensed under the GNU General Public License version 3, the LICENSE of that repository at that commit (the files
// themselves carry no copyright notice); Classic Cart Studio does not change its terms. The rest of this project's FelLib folder stays
// derived from FelLib commit e28ddfed0e2dea29279fb37fa379329329fa6cca (the Hakchi2 CE 3.9.3 submodule pin).
// Changes for Classic Cart Studio, Copyright (C) 2026 Rance9, GPL-3.0-or-later (2026-12-20):
//   - the question and the status are written and read as fixed little-endian byte layouts (31 and 13 bytes) instead of marshaled
//     structures; the question's fields and values are upstream's (signature 0x43425355, tag 0x4b485348 plus the question's number,
//     32 bytes of data to the PC, command length 2, command 0xF8 and the question's number);
//   - only the two questions the switch needs are kept: probe (0, reply "usb_update_probe_ok") and enter FEL (2, reply "usb_update_efex");
//     upstream's exit question (1) is not used;
//   - the questions run over IFelUsb (CcsConsole.Usb) opened in the update mode (OpenUpdate), so they can run against a simulated device;
//   - every read is bounded (a read that brings nothing ends the question) and a wrong or missing answer comes back as its reason in plain
//     words (UsbUpdateAnswer.Problem) instead of a null reply; the reply must be exactly the expected text followed by zero bytes;
//   - the status's data residue is not checked (as upstream).
// Nothing here writes to the console's storage: the update mode is only asked whether it answers and then to switch to FEL.
using CcsConsole.Usb;
using System;
using System.Linq;
using System.Text;

namespace FelLib
{
    public enum UsbUpdateQuestion : byte { Probe = 0, EnterFel = 2 }

    /// <summary>one question's outcome: Ok only when the status and the reply are exactly as expected; otherwise Problem says what was wrong</summary>
    public sealed class UsbUpdateAnswer
    {
        public bool Ok; public string Reply, Problem;
    }

    public static class UsbUpdate
    {
        public const uint CommandSignature = 0x43425355, StatusSignature = 0x53425355, TagBase = 0x4b485348;
        public const int CommandBytes = 31, ReplyBytes = 32, StatusBytes = 13, Timeout = 1000;
        public const byte Opcode = 0xF8;
        public const string ProbeReply = "usb_update_probe_ok", EnterFelReply = "usb_update_efex";

        public static string Expected(UsbUpdateQuestion q) => q == UsbUpdateQuestion.Probe ? ProbeReply : EnterFelReply;
        public static uint Tag(UsbUpdateQuestion q) => TagBase + (uint)q;

        /// <summary>the 31-byte question: signature, tag, data length 32, flags 0x80 (data to the PC), LUN 0, command length 2, then the
        /// 16-byte command block (0xF8, the question's number, zeros)</summary>
        public static byte[] Command(UsbUpdateQuestion q)
        {
            var b = new byte[CommandBytes];
            BitConverter.GetBytes(CommandSignature).CopyTo(b, 0);
            BitConverter.GetBytes(Tag(q)).CopyTo(b, 4);
            BitConverter.GetBytes((uint)ReplyBytes).CopyTo(b, 8);
            b[12] = 0x80; b[13] = 0; b[14] = 2; b[15] = Opcode; b[16] = (byte)q;
            return b;
        }

        /// <summary>sends one question on a device opened in the update mode and reads its reply and status (each read bounded by its
        /// timeout). Never throws: a transport error is a Problem too.</summary>
        public static UsbUpdateAnswer Ask(IFelUsb usb, UsbUpdateQuestion q)
        {
            var a = new UsbUpdateAnswer();
            try
            {
                var cmd = Command(q); int pos = 0;
                while (pos < cmd.Length)
                {
                    int l = usb.Write(cmd, pos, cmd.Length - pos, Timeout);
                    if (l <= 0) { a.Problem = global::CcsConsole.L10n.Msg.T("workbench.updatemode.question_not_sent"); return a; }
                    pos += l;
                }
                var reply = ReadExactly(usb, ReplyBytes, a); if (reply == null) return a;
                var status = ReadExactly(usb, StatusBytes, a); if (status == null) return a;
                a.Reply = Printable(reply);
                uint sig = BitConverter.ToUInt32(status, 0), tag = BitConverter.ToUInt32(status, 4);
                if (sig != StatusSignature) { a.Problem = global::CcsConsole.L10n.Msg.T("workbench.updatemode.status_signature", "value", sig.ToString("X8")); return a; }
                if (tag != Tag(q)) { a.Problem = global::CcsConsole.L10n.Msg.T("workbench.updatemode.status_tag", "value", tag.ToString("X8"), "expected", Tag(q).ToString("X8")); return a; }
                if (status[12] != 0) { a.Problem = global::CcsConsole.L10n.Msg.T("workbench.updatemode.status_error", "value", status[12].ToString()); return a; }
                var want = Encoding.ASCII.GetBytes(Expected(q));
                if (!reply.Take(want.Length).SequenceEqual(want) || reply.Skip(want.Length).Any(x => x != 0))
                { a.Problem = global::CcsConsole.L10n.Msg.T("workbench.updatemode.reply_wrong", "reply", a.Reply, "expected", Expected(q)); return a; }
                a.Ok = true; return a;
            }
            catch (Exception ex) { a.Problem = global::CcsConsole.L10n.Msg.T("workbench.updatemode.no_answer", "error", ex.Message); return a; }
        }

        static byte[] ReadExactly(IFelUsb usb, int n, UsbUpdateAnswer a)
        {
            var b = new byte[n]; int pos = 0;
            while (pos < n)
            {
                int l = usb.Read(b, pos, n - pos, Timeout);
                if (l <= 0) { a.Problem = global::CcsConsole.L10n.Msg.T("workbench.updatemode.answer_short", "got", pos, "total", n); return null; }
                pos += l;
            }
            return b;
        }

        /// <summary>a reply as text for a message: its bytes up to the first zero, printable ASCII only (anything else as '?')</summary>
        static string Printable(byte[] b)
        {
            int end = Array.IndexOf(b, (byte)0); if (end < 0) end = b.Length;
            return new string(b.Take(end).Select(x => x >= 0x20 && x < 0x7F ? (char)x : '?').ToArray());
        }
    }
}

// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The operations that pause or start the console's menu, or write its Auto-Shutdown, name the word of the operation that began last
// (ConsoleOps.RequestBegin). Tests that are about something else begin once with Word and call these short forms.
using CcsWorker.Ops;
using System.Collections.Generic;

namespace CcsWorker.Tests
{
    static class Requests
    {
        public const string Word = "00000000000000f1";
        public static Dictionary<string, object> MenuPause(this ConsoleOps o, string owner = null, string token = null) => o.MenuPause(owner, token, Word);
        public static Dictionary<string, object> MenuResume(this ConsoleOps o, string owner = null) => o.MenuResume(owner, Word);
        public static Dictionary<string, object> AutoShutdownSet(this ConsoleOps o, string value, string expect, string record, string recordExpect = "keep", Dictionary<string, object> menu = null)
            => o.AutoShutdownSet(value, expect, record, recordExpect, menu, Word);
    }
}

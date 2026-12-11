// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// A check's reason kept as its message key and values until the place that shows it picks the whole sentence: the message has one form
// for each place (a select on "place"), so no place joins a reason to its own words.
namespace CcsBackup.L10n
{
    public sealed class Why
    {
        public readonly string Key; readonly object[] values;
        public Why(string key, params object[] values) { Key = key; this.values = values ?? new object[0]; }
        /// <summary>the whole sentence for one place: the message's form for that place, with the place's own values (name/value pairs)</summary>
        public string In(string place, params object[] placeValues)
        {
            var a = new object[2 + placeValues.Length + values.Length];
            a[0] = "place"; a[1] = place; placeValues.CopyTo(a, 2); values.CopyTo(a, 2 + placeValues.Length);
            return Msg.T(Key, a);
        }
    }
}

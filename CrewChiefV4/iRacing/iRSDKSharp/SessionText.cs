using System;
using System.Text;

namespace iRSDKSharp
{
    /// <summary>
    /// Arbeitsmappe 0.51, A3 (iRacing Suzuka 07.12.): Im Funkprotokoll standen „StÃphane Fleury“, „MichaÅ GÅadysz“ und
    /// „Teodor HudaÄin“. iRacings Session-Beschreibung (YAML) ist UTF-8 (die Renn-IBT dekodiert fehlerfrei als UTF-8, „Hudačin“
    /// gibt es in Windows-1252 gar nicht); gelesen wurde sie mit Encoding.Default bzw. Windows-1252. Jetzt streng als UTF-8; nur
    /// wenn das scheitert (ältere Dateien), als Windows-1252.
    /// </summary>
    public static class SessionText
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string Decode(byte[] data) => data == null ? "" : Decode(data, 0, data.Length);

        public static string Decode(byte[] data, int offset, int count)
        {
            if (data == null || count <= 0) return "";
            // Nur bis zur ersten Null: dahinter kann ein Rest einer älteren, längeren Beschreibung stehen.
            int end = Array.IndexOf(data, (byte)0, offset, Math.Min(count, data.Length - offset));
            if (end >= 0) count = end - offset;
            if (count <= 0) return "";
            try { return StrictUtf8.GetString(data, offset, count); }
            catch (ArgumentException)
            {
                try { return Encoding.GetEncoding(1252).GetString(data, offset, count); }
                catch (Exception) { return Encoding.Default.GetString(data, offset, count); }
            }
        }
    }
}

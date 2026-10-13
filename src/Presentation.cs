using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace IsvsMcp
{
    // Presentation assets only. Embedded so reports and MCP panels need no network.
    public static class Presentation
    {
        public static byte[] Asset(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("IsvsMcp.assets." + name))
            {
                if (stream == null) throw new InvalidOperationException("Missing presentation asset: " + name + ". Rebuild with build.ps1.");
                using (var bytes = new MemoryStream()) { stream.CopyTo(bytes); return bytes.ToArray(); }
            }
        }

        public static string DataUri(string name, string mime)
        {
            return "data:" + mime + ";base64," + Convert.ToBase64String(Asset(name));
        }

        /// <summary>The report's styles: Cognex deck layout with Arial Black / Arial (system fonts, nothing to download).</summary>
        public static string Styles()
        {
            return Encoding.UTF8.GetString(Asset("report.css"));
        }

        /// <summary>The Cognex wordmark as inline SVG; its colour follows the CSS colour of where it is placed.</summary>
        public static string Wordmark(string cssClass)
        {
            var svg = Encoding.UTF8.GetString(Asset("cognex-wordmark.svg")).Trim();
            return svg.Replace("<svg ", "<svg class=\"" + cssClass + "\" ");
        }

        // kept for older callers: the wordmark in black
        public static string Logo() { return Wordmark("cognex-logo"); }
    }
}

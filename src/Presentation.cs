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

        public static string Styles()
        {
            return "@font-face{font-family:'Space Grotesk';font-style:normal;font-weight:300 700;font-display:swap;src:url('" +
                DataUri("space-grotesk.woff2", "font/woff2") + "') format('woff2')}\n" +
                Encoding.UTF8.GetString(Asset("design-tokens.css")) + "\n" + Encoding.UTF8.GetString(Asset("report.css"));
        }

        public static string Logo()
        {
            return "<img class=\"cognex-logo\" alt=\"Cognex\" width=\"116\" height=\"14\" src=\"" + DataUri("cognex-logo.png", "image/png") + "\">";
        }

        public static string Mark()
        {
            return "<img class=\"product-icon\" alt=\"\" width=\"84\" height=\"84\" src=\"" + DataUri("insight-mark.png", "image/png") + "\">";
        }
    }
}

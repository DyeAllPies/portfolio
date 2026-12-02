using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Billing.Tiss;

public static class TissHash
{
    /// <summary>
    /// MD5, lowercase hex, over the concatenated values of every leaf element of the message
    /// in document order (the epilogo excluded), encoded ISO-8859-1.
    /// </summary>
    public static string Compute(XElement mensagem)
    {
        var sb = new StringBuilder();
        foreach (var e in mensagem.Descendants())
        {
            if (e.HasElements) continue;
            if (e.Name.LocalName == "epilogo" || e.Ancestors().Any(a => a.Name.LocalName == "epilogo")) continue;
            sb.Append(e.Value);
        }
        var bytes = Encoding.Latin1.GetBytes(sb.ToString());
        return Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
    }
}

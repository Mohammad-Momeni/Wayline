using System.Text;

namespace Wayline;

internal static class ImportText
{
    // Older builds read UTF-8 child output using the Windows console code page.
    // Repair only a lossless Windows-1252 -> UTF-8 roundtrip with fewer telltales.
    internal static bool LooksGarbled(string value)=>value.Any(c=>"ÃÂØÙÐÑðŸ".Contains(c));
    internal static string Repair(string value)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        static int Score(string text)=>text.Count(c=>"ÃÂØÙÐÑðŸ".Contains(c));
        for(int pass=0;pass<2 && Score(value)>0;pass++)
        {
            try
            {
                var legacy=Encoding.GetEncoding(1252,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
                string decoded=new UTF8Encoding(false,true).GetString(legacy.GetBytes(value));
                if(Score(decoded)>=Score(value))break;
                value=decoded;
            }
            catch(ArgumentException){break;}
        }
        return value;
    }
}

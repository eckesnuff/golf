using System;
using Jint;
using Jint.Runtime;

namespace backend.Services
{
    /// <summary>
    /// Kör JavaScript som modellen har skrivit mot EN spelares rundor.
    /// Jint är en ren .NET-tolk: utan AllowClr finns ingen åtkomst till filer,
    /// nätverk eller .NET-typer. Det enda motorn ser är json-strängen vi skickar in.
    /// </summary>
    public static class JsSandbox
    {
        public const int MaxResultChars = 8_000;

        public static (string Output, bool IsError) Run(string roundsJson, string code)
        {
            var engine = new Engine(o => o
                .Strict()
                .TimeoutInterval(TimeSpan.FromSeconds(10))
                .LimitMemory(200_000_000)
                .LimitRecursion(64)
                .MaxStatements(20_000_000)
                .MaxArraySize(1_000_000));

            engine.SetValue("__rounds", roundsJson);

            try
            {
                var wrapped =
                    "(function(){ const rounds = JSON.parse(__rounds);\n" +
                    "const __r = (function(rounds){\n" + code + "\n})(rounds);\n" +
                    "return __r === undefined ? 'undefined' : JSON.stringify(__r); })()";

                var result = engine.Evaluate(wrapped);
                var text = result.IsString() ? result.AsString() : result.ToString();

                if (text.Length > MaxResultChars)
                    text = text[..MaxResultChars] +
                           $"\n...[TRUNKERAT: resultatet var {text.Length} tecken. Aggregera mer och returnera mindre.]";
                return (text, false);
            }
            catch (TimeoutException)
            {
                return ("Fel: tidsgränsen (10 s) överskreds. Förenkla koden.", true);
            }
            catch (MemoryLimitExceededException)
            {
                return ("Fel: minnestaket överskreds. Returnera mindre data.", true);
            }
            catch (StatementsCountOverflowException)
            {
                return ("Fel: för många operationer. Förenkla koden.", true);
            }
            catch (RecursionDepthOverflowException)
            {
                return ("Fel: för djup rekursion.", true);
            }
            catch (JavaScriptException ex)
            {
                return ($"JavaScript-fel: {ex.Message}", true);
            }
            catch (Exception ex)
            {
                return ($"Fel: {ex.GetType().Name}: {ex.Message}", true);
            }
        }
    }
}

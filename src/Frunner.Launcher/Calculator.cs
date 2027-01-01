using System.Globalization;
using System.Text;

namespace Frunner.Launcher;

/// <summary>
/// Küçük ifade çözücü (özyinelemeli iniş). Türkçe sayı yazımı önceliklidir: "1.250,5" = 1250,5.
/// decimal kullanılır: 0,1 + 0,2 = 0,3 (double'daki 0,30000000000000004 yok).
/// </summary>
public static class Calculator
{
    const int MaxLength = 200;
    const string ExpressionChars = "0123456789.,+-*/^%()×÷ ";
    const string Operators = "+-*/^%×÷";

    public static bool LooksLikeExpression(string query)
    {
        var q = query.Trim();
        if (q.StartsWith('=')) return true;
        if (q.Length == 0 || q.Any(c => !ExpressionChars.Contains(c)) || !q.Any(char.IsAsciiDigit)) return false;
        // "2024-01-15", "12-345": tarih ve parça numarası; dosya araması kalsın ("=12-345" ya da "12 - 345" hesaplar).
        if (q.All(c => char.IsAsciiDigit(c) || c == '-')) return false;
        for (int i = 1; i < q.Length; i++)
            if (Operators.Contains(q[i])) return true;
        return false;
    }

    public static bool TryEvaluate(string expression, out decimal value)
    {
        value = 0;
        var text = expression.Trim().TrimStart('=').Trim();
        if (text.Length == 0 || text.Length > MaxLength) return false;
        try
        {
            var parser = new Parser(text);
            value = parser.ParseExpression();
            parser.SkipSpaces();
            return parser.AtEnd;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or DivideByZeroException)
        {
            return false;
        }
    }

    /// <summary>Sayıyı şimdiki dilin biçimiyle yazar (Türkçe 1.234,56 · English 1,234.56).</summary>
    public static string Format(decimal value) => Frunner.Core.Loc.Number(value);

    sealed class Parser(string text)
    {
        int _pos;

        public bool AtEnd => _pos >= text.Length;

        public void SkipSpaces()
        {
            while (_pos < text.Length && text[_pos] == ' ') _pos++;
        }

        char Peek()
        {
            SkipSpaces();
            return _pos < text.Length ? text[_pos] : '\0';
        }

        // ifade = terim { (+ | -) terim }
        public decimal ParseExpression()
        {
            var value = ParseTerm();
            while (true)
            {
                var c = Peek();
                if (c == '+') { _pos++; value += ParseTerm(); }
                else if (c == '-') { _pos++; value -= ParseTerm(); }
                else return value;
            }
        }

        // terim = üs { (* | × | / | ÷) üs }
        decimal ParseTerm()
        {
            var value = ParsePower();
            while (true)
            {
                var c = Peek();
                if (c is '*' or '×') { _pos++; value *= ParsePower(); }
                else if (c is '/' or '÷')
                {
                    _pos++;
                    var divisor = ParsePower();
                    if (divisor == 0) throw new DivideByZeroException();
                    value /= divisor;
                }
                else return value;
            }
        }

        // üs = tekli [ ^ üs ]   (sağdan birleşir)
        decimal ParsePower()
        {
            var baseValue = ParseUnary();
            if (Peek() != '^') return baseValue;
            _pos++;
            var exponent = ParsePower();
            if (exponent != decimal.Truncate(exponent) || Math.Abs(exponent) > 64) throw new FormatException("üs");
            decimal result = 1;
            for (int i = 0; i < Math.Abs(exponent); i++) result *= baseValue;
            if (exponent < 0)
            {
                if (result == 0) throw new DivideByZeroException();
                result = 1 / result;
            }
            return result;
        }

        // tekli = (+ | - | %) tekli | birincil [%]
        decimal ParseUnary()
        {
            var c = Peek();
            if (c == '+') { _pos++; return ParseUnary(); }
            if (c == '-') { _pos++; return -ParseUnary(); }
            if (c == '%') { _pos++; return ParseUnary() / 100; }
            var value = ParsePrimary();
            if (Peek() == '%') { _pos++; value /= 100; }
            return value;
        }

        decimal ParsePrimary()
        {
            if (Peek() == '(')
            {
                _pos++;
                var inner = ParseExpression();
                if (Peek() != ')') throw new FormatException("kapanmayan parantez");
                _pos++;
                return inner;
            }
            int start = _pos;
            while (_pos < text.Length && (char.IsAsciiDigit(text[_pos]) || text[_pos] is '.' or ','))
                _pos++;
            if (_pos == start) throw new FormatException("sayı bekleniyordu");
            return ParseNumber(text[start.._pos]);
        }

        static decimal ParseNumber(string token)
        {
            if (Frunner.Core.Loc.Code == "en") return ParseEnglishNumber(token); // English arayüz: 1,234.56 (virgül binlik, nokta ondalık)
            string normalized;
            if (token.Contains(','))
            {
                if (token.Count(ch => ch == ',') > 1) throw new FormatException("birden çok ondalık virgül");
                normalized = token.Replace(".", "").Replace(',', '.');
            }
            else if (IsThousandsGrouped(token))
            {
                normalized = token.Replace(".", "");
            }
            else
            {
                normalized = token;
            }
            return decimal.Parse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }

        static decimal ParseEnglishNumber(string token)
        {
            if (token.Count(ch => ch == '.') > 1) throw new FormatException("multiple decimal points");
            return decimal.Parse(token.Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }

        // "1.250" ya da "1.250.000": her noktadan sonra tam 3 rakam.
        static bool IsThousandsGrouped(string token)
        {
            var groups = token.Split('.');
            if (groups.Length < 2 || groups[0].Length is 0 or > 3) return false;
            for (int i = 1; i < groups.Length; i++)
                if (groups[i].Length != 3) return false;
            return true;
        }
    }
}

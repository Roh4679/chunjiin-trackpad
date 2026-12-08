using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ChunjiinPad
{
    /// <summary>천지인 조합 엔진: 탭 입력(획/자음키)을 받아 현재 조합 중인 문자열을 만든다.</summary>
    public class CheonjiinEngine
    {
        class Unit
        {
            public bool IsVowel;
            public string Strokes = ""; // 모음: 'i'(ㅣ) '.'(ㆍ) '-'(ㅡ) 조합
            public int Key;             // 자음 키 번호
            public int Cycle;           // 같은 키 반복 횟수
            public DateTime Time;
        }

        // 자음 키: 누를 때마다 순환
        public static readonly string[][] Consonants =
        {
            new[] { "ㄱ", "ㅋ", "ㄲ" },
            new[] { "ㄴ", "ㄹ" },
            new[] { "ㄷ", "ㅌ", "ㄸ" },
            new[] { "ㅂ", "ㅍ", "ㅃ" },
            new[] { "ㅅ", "ㅎ", "ㅆ" },
            new[] { "ㅈ", "ㅊ", "ㅉ" },
            new[] { "ㅇ", "ㅁ" },
        };

        static readonly Dictionary<string, string> Vowels = new Dictionary<string, string>
        {
            ["i"] = "ㅣ", ["."] = "ㆍ", [".."] = "‥", ["-"] = "ㅡ",
            ["i."] = "ㅏ", ["i.."] = "ㅑ", [".i"] = "ㅓ", ["..i"] = "ㅕ",
            [".-"] = "ㅗ", ["..-"] = "ㅛ", ["-."] = "ㅜ", ["-.."] = "ㅠ",
            ["-i"] = "ㅢ", ["i.i"] = "ㅐ", ["i..i"] = "ㅒ", [".ii"] = "ㅔ", ["..ii"] = "ㅖ",
            [".-i"] = "ㅚ", [".-i."] = "ㅘ", [".-i.i"] = "ㅙ",
            ["-.i"] = "ㅟ", ["-..i"] = "ㅝ", ["-..ii"] = "ㅞ",
        };

        const string Initials = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
        const string Medials = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
        const string Finals = "ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";

        static readonly Dictionary<string, string> DoubleFinals = new Dictionary<string, string>
        {
            ["ㄱㅅ"] = "ㄳ", ["ㄴㅈ"] = "ㄵ", ["ㄴㅎ"] = "ㄶ", ["ㄹㄱ"] = "ㄺ", ["ㄹㅁ"] = "ㄻ",
            ["ㄹㅂ"] = "ㄼ", ["ㄹㅅ"] = "ㄽ", ["ㄹㅌ"] = "ㄾ", ["ㄹㅍ"] = "ㄿ", ["ㄹㅎ"] = "ㅀ", ["ㅂㅅ"] = "ㅄ",
        };

        /// <summary>같은 자음 키를 이 시간 안에 다시 누르면 다음 글자로 바뀜(ㄱ→ㅋ→ㄲ).</summary>
        public TimeSpan CycleTimeout = TimeSpan.FromSeconds(0.5);

        readonly List<Unit> units = new List<Unit>();

        public bool IsEmpty => units.Count == 0;
        public void Clear() => units.Clear();

        public void AddConsonant(int key, DateTime now)
        {
            var last = units.Count > 0 ? units[units.Count - 1] : null;
            if (last != null && !last.IsVowel && last.Key == key && now - last.Time < CycleTimeout)
            {
                last.Cycle = (last.Cycle + 1) % Consonants[key].Length;
                last.Time = now;
                return;
            }
            units.Add(new Unit { Key = key, Time = now });
        }

        /// <param name="stroke">'i' = ㅣ, '.' = ㆍ, '-' = ㅡ</param>
        public void AddStroke(char stroke)
        {
            var last = units.Count > 0 ? units[units.Count - 1] : null;
            if (last != null && last.IsVowel && Vowels.ContainsKey(last.Strokes + stroke))
            {
                last.Strokes += stroke;
                return;
            }
            units.Add(new Unit { IsVowel = true, Strokes = stroke.ToString() });
        }

        public void Backspace()
        {
            if (units.Count == 0) return;
            var last = units[units.Count - 1];
            if (last.IsVowel && last.Strokes.Length > 1)
                last.Strokes = last.Strokes.Substring(0, last.Strokes.Length - 1);
            else
                units.RemoveAt(units.Count - 1);
        }

        public string Text()
        {
            var jamo = units.Select(u => u.IsVowel ? Vowels[u.Strokes] : Consonants[u.Key][u.Cycle]).ToList();
            return Compose(jamo);
        }

        static bool IsVowel(string j) => j.Length == 1 && Medials.IndexOf(j[0]) >= 0;
        static bool IsVowelish(string j) => IsVowel(j) || j == "ㆍ" || j == "‥";
        static bool IsCons(string j) => j.Length == 1 && Initials.IndexOf(j[0]) >= 0;

        /// <summary>자모 목록을 완성형 한글로 조합.</summary>
        public static string Compose(List<string> j)
        {
            var sb = new StringBuilder();
            int n = j.Count, i = 0;
            bool VowelAt(int k) => k < n && IsVowelish(j[k]);

            while (i < n)
            {
                if (IsCons(j[i]) && i + 1 < n && IsVowel(j[i + 1]))
                {
                    int L = Initials.IndexOf(j[i][0]);
                    int V = Medials.IndexOf(j[i + 1][0]);
                    int T = 0;
                    i += 2;
                    if (i < n && IsCons(j[i]) && !VowelAt(i + 1))
                    {
                        if (i + 1 < n && IsCons(j[i + 1]) && !VowelAt(i + 2)
                            && DoubleFinals.TryGetValue(j[i] + j[i + 1], out var d))
                        {
                            T = Finals.IndexOf(d[0]) + 1;
                            i += 2;
                        }
                        else
                        {
                            int f = Finals.IndexOf(j[i][0]);
                            if (f >= 0) { T = f + 1; i++; }
                        }
                    }
                    sb.Append((char)(0xAC00 + (L * 21 + V) * 28 + T));
                }
                else
                {
                    sb.Append(j[i]);
                    i++;
                }
            }
            return sb.ToString();
        }
    }
}

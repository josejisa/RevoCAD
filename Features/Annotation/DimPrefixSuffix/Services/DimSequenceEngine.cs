using System;
using System.Text;
using System.Text.RegularExpressions;
using RevoCAD.Models;

namespace RevoCAD.Services
{
    /// <summary>
    /// Generates sequential tokens (numeric, alphabetic, or alphanumeric combinations like A1, A01, 1A)
    /// and builds associative AutoCAD DimensionText strings preserving the '&lt;&gt;' measurement token.
    /// </summary>
    public static class DimSequenceEngine
    {
        private static readonly Regex TrailingNumberRegex = new Regex(@"^(.*?)(\d+)$", RegexOptions.Compiled);
        private static readonly Regex TrailingLettersRegex = new Regex(@"^(.*?)([A-Za-z]+)$", RegexOptions.Compiled);

        public static string GenerateToken(string startToken, int zeroBasedIndex, int step = 1)
        {
            if (string.IsNullOrEmpty(startToken))
                return string.Empty;

            if (zeroBasedIndex <= 0 || step <= 0)
                return startToken;

            int offset = zeroBasedIndex * step;

            Match numMatch = TrailingNumberRegex.Match(startToken);
            if (numMatch.Success)
            {
                string head = numMatch.Groups[1].Value;
                string digits = numMatch.Groups[2].Value;
                if (long.TryParse(digits, out long startNum))
                {
                    long nextNum = startNum + offset;
                    string formatted = digits.Length > 1 && digits.StartsWith("0")
                        ? nextNum.ToString().PadLeft(digits.Length, '0')
                        : nextNum.ToString();
                    return head + formatted;
                }
            }

            Match letterMatch = TrailingLettersRegex.Match(startToken);
            if (letterMatch.Success)
            {
                string head = letterMatch.Groups[1].Value;
                string letters = letterMatch.Groups[2].Value;
                return head + IncrementLetters(letters, offset);
            }

            return startToken;
        }

        public static string BuildDimensionText(
            string currentDimensionText,
            DimPrefixSuffixOptions options,
            int sequenceIndex,
            out bool skippedManualOverride)
        {
            skippedManualOverride = false;

            string raw = currentDimensionText ?? string.Empty;
            bool hasToken = raw.Contains("<>");
            bool isManualOverride = !string.IsNullOrEmpty(raw) && !hasToken;

            if (isManualOverride && options.SkipManualOverrides)
            {
                skippedManualOverride = true;
                return raw;
            }

            if (options.ExistingMode == DimExistingMode.ClearPrefixSuffix)
            {
                return string.Empty;
            }

            string existingPrefix = string.Empty;
            string existingSuffix = string.Empty;

            if (hasToken)
            {
                int idx = raw.IndexOf("<>", StringComparison.Ordinal);
                existingPrefix = raw.Substring(0, idx);
                existingSuffix = raw.Substring(idx + 2);
            }

            string newPrefix = ResolvePart(options.PrefixMode, options.PrefixValue, options.PrefixSeparator, options.PrefixStep, sequenceIndex, isPrefix: true);
            string newSuffix = ResolvePart(options.SuffixMode, options.SuffixValue, options.SuffixSeparator, options.SuffixStep, sequenceIndex, isPrefix: false);

            string finalPrefix;
            string finalSuffix;

            if (options.ExistingMode == DimExistingMode.AppendToExisting)
            {
                finalPrefix = newPrefix + existingPrefix;
                finalSuffix = existingSuffix + newSuffix;
            }
            else
            {
                finalPrefix = newPrefix;
                finalSuffix = newSuffix;
            }

            if (string.IsNullOrEmpty(finalPrefix) && string.IsNullOrEmpty(finalSuffix))
            {
                return string.Empty;
            }

            return finalPrefix + "<>" + finalSuffix;
        }

        public static string FormatPreview(string dimensionText, string measuredDisplay)
        {
            string value = string.IsNullOrEmpty(measuredDisplay) ? "<>" : measuredDisplay;
            if (string.IsNullOrEmpty(dimensionText))
                return value;

            return dimensionText.Replace("<>", value);
        }

        private static string ResolvePart(
            DimTextInputMode mode,
            string value,
            string separator,
            int step,
            int index,
            bool isPrefix)
        {
            if (mode == DimTextInputMode.None)
                return string.Empty;

            string token = mode == DimTextInputMode.Sequence
                ? GenerateToken(value ?? string.Empty, index, step)
                : (value ?? string.Empty);

            if (string.IsNullOrEmpty(token))
                return string.Empty;

            string sep = separator ?? string.Empty;
            return isPrefix ? token + sep : sep + token;
        }

        private static string IncrementLetters(string letters, int offset)
        {
            bool isLower = char.IsLower(letters[letters.Length - 1]);
            char baseChar = isLower ? 'a' : 'A';

            long value = 0;
            foreach (char ch in letters)
            {
                int digit = char.ToUpperInvariant(ch) - 'A' + 1;
                value = value * 26 + digit;
            }

            value += offset;

            var sb = new StringBuilder();
            while (value > 0)
            {
                value--;
                int rem = (int)(value % 26);
                sb.Insert(0, (char)(baseChar + rem));
                value /= 26;
            }

            return sb.ToString();
        }
    }
}

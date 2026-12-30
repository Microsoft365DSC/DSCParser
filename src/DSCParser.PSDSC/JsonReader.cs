using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DSCParser.PSDSC
{
    /// <summary>
    /// Converts JSON text to dictionaries, arrays and simple values.
    /// </summary>
    internal sealed class JsonReader
    {
        private readonly string _text;
        private int _position;

        private JsonReader(string text)
        {
            _text = text;
        }

        /// <summary>
        /// Converts one JSON value. Objects become a dictionary with case-sensitive keys, arrays an object
        /// array, integers a long and all other numbers a double.
        /// </summary>
        public static object? Parse(string text)
        {
            JsonReader reader = new(text);
            object? value = reader.ReadValue();
            reader.SkipWhitespace();
            if (reader._position != text.Length)
            {
                throw reader.CreateException("Unexpected text after the value");
            }

            return value;
        }

        private object? ReadValue()
        {
            SkipWhitespace();
            switch (Peek())
            {
                case '{':
                    return ReadObject();
                case '[':
                    return ReadArray();
                case '"':
                    return ReadString();
                case 't':
                    ReadLiteral("true");
                    return true;
                case 'f':
                    ReadLiteral("false");
                    return false;
                case 'n':
                    ReadLiteral("null");
                    return null;
                default:
                    return ReadNumber();
            }
        }

        private Dictionary<string, object?> ReadObject()
        {
            Dictionary<string, object?> result = new(StringComparer.Ordinal);
            Expect('{');
            if (TryConsume('}'))
            {
                return result;
            }

            do
            {
                string name = ReadString();
                Expect(':');
                result[name] = ReadValue();
            }
            while (TryConsume(','));

            Expect('}');
            return result;
        }

        private object?[] ReadArray()
        {
            List<object?> result = [];
            Expect('[');
            if (TryConsume(']'))
            {
                return [];
            }

            do
            {
                result.Add(ReadValue());
            }
            while (TryConsume(','));

            Expect(']');
            return [.. result];
        }

        private string ReadString()
        {
            Expect('"');
            StringBuilder? builder = null;
            int start = _position;
            while (Peek() != '"')
            {
                if (_text[_position] != '\\')
                {
                    _position++;
                    continue;
                }

                builder ??= new StringBuilder();
                _ = builder.Append(_text, start, _position - start);
                _position++;
                _ = builder.Append(ReadEscape());
                start = _position;
            }

            string remainder = _text.Substring(start, _position - start);
            _position++;
            return builder is null ? remainder : builder.Append(remainder).ToString();
        }

        private char ReadEscape()
        {
            char escape = Peek();
            _position++;
            return escape switch
            {
                '"' or '\\' or '/' => escape,
                'b' => '\b',
                'f' => '\f',
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                'u' => ReadUnicodeEscape(),
                _ => throw CreateException("Invalid escape sequence")
            };
        }

        private char ReadUnicodeEscape()
        {
            const int length = 4;
            if (_position + length > _text.Length ||
                !ushort.TryParse(_text.Substring(_position, length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort code))
            {
                throw CreateException("Invalid unicode escape sequence");
            }

            _position += length;
            return (char)code;
        }

        private object ReadNumber()
        {
            int start = _position;
            while (_position < _text.Length && IsNumberCharacter(_text[_position]))
            {
                _position++;
            }

            string number = _text.Substring(start, _position - start);
            if (long.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer))
            {
                return integer;
            }

            if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double real))
            {
                return real;
            }

            _position = start;
            throw CreateException("Unexpected character");
        }

        private static bool IsNumberCharacter(char value)
        {
            return value is (>= '0' and <= '9') or '-' or '+' or '.' or 'e' or 'E';
        }

        private void ReadLiteral(string literal)
        {
            if (string.CompareOrdinal(_text, _position, literal, 0, literal.Length) != 0)
            {
                throw CreateException("Unexpected character");
            }

            _position += literal.Length;
        }

        private void Expect(char expected)
        {
            if (!TryConsume(expected))
            {
                throw CreateException($"Expected '{expected}'");
            }
        }

        private bool TryConsume(char expected)
        {
            SkipWhitespace();
            if (Peek() != expected)
            {
                return false;
            }

            _position++;
            return true;
        }

        private char Peek()
        {
            return _position < _text.Length ? _text[_position] : throw CreateException("Unexpected end of the text");
        }

        private void SkipWhitespace()
        {
            while (_position < _text.Length && _text[_position] is (' ' or '\t' or '\r' or '\n'))
            {
                _position++;
            }
        }

        private FormatException CreateException(string message)
        {
            return new FormatException($"{message} at position {_position}.");
        }
    }
}

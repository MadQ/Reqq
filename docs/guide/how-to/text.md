# Text

Short answers for working with text: taking it apart, searching, changing and writing it. A string is .NET's `string`, so
.NET's members and the `Regex` class work, and none of the samples here needs a grant.

Positions count from 0. A string is never changed: each method gives a new one, so keep the result.

## Split a line into parts

`Split` cuts at a character or a string. `parse` cuts by a template and puts the parts straight into variables.

```rexx
line = "Ada,Lovelace,,London"
parts = line.Split(',')
say parts.Length parts[0] parts[3]
say line.Split(',', RemoveEmptyEntries).Length
say "  one   two ".Split(' ', RemoveEmptyEntries or TrimEntries).Length

parse var line first "," last "," rest
say first "|" last "|" rest
```

```output
4 Ada London
3
2
Ada | Lovelace | ,London
```

- Two separators with nothing between them give an empty part. `RemoveEmptyEntries` drops those, and `TrimEntries` removes the
	blanks around each part.
- For several separators, pass a list: `line.Split([',', ';'])`.
- The last target of a `parse` template takes all that is left. [Parsing text](../../language/parsing.md) has the template rules,
	which also cut by column.

## Join text

A blank between two values joins them with a blank, `||` joins them with none, and a `$"…"` string holds values in braces.
`string.Join` puts a separator between the items of a collection.

```rexx
name = "Ada"
born = 1815
say name born
say name || "-" || born
say $"{name} was born in {born}."
say string.Join(", ", ["tea", "milk", "sugar"])
```

```output
Ada 1815
Ada-1815
Ada was born in 1815.
tea, milk, sugar
```

`+` doesn't join text: it is arithmetic. A collection that you `say` shows the name of its type, so join its items. More in
[concatenation](../../language/expressions.md#concatenation).

## Search in text

```rexx
line = "Ada,Lovelace,London"
say line.Contains("love") line.Contains("love", OrdinalIgnoreCase)
say line.StartsWith("Ada") line.EndsWith("don")
say line.IndexOf(',') line.LastIndexOf(',') line.IndexOf("Paris")
say line.Substring(4, 8)
say line[0]
```

```output
False True
True True
3 12 -1
Lovelace
A
```

- `IndexOf` gives -1 when the text isn't there.
- `Substring(start, length)` cuts a part out. A start or length that goes past the end raises `ArgumentOutOfRangeException`,
	so check `Length` first when the text may be short.
- `StartsWith`, `EndsWith`, `IndexOf` and `LastIndexOf` follow the current culture when they look for a string, and `Contains`
	doesn't. For the same answer on every machine, such as for file names and codes, add `Ordinal`: `line.StartsWith("Ada", Ordinal)`.

## Replace text

```rexx
line = "red fish, Red sky"
say line.Replace("red", "blue")
say line.Replace("red", "blue", OrdinalIgnoreCase)
```

```output
blue fish, Red sky
blue fish, blue sky
```

`Replace` changes every place where the text is found.

## Use a regular expression

`Regex` is .NET's, with .NET's pattern syntax. Write a pattern as a `@"…"` string, where `\` is an ordinary character. In a plain
string, `"\d"` is an error.

```rexx
text = "order 66 on 2026-12-23, order 7 on 2027-01-02"

found = Regex.Match(text, @"order (\d+)")
if found.Success then say found.Groups[1].Value

do hit over Regex.Matches(text, @"order (?<number>\d+)").Cast of Match()
	say "number" hit.Groups["number"].Value "at" hit.Index
end

say Regex.Replace(text, @"(\d{4})-(\d\d)-(\d\d)", "$3/$2/$1")
say string.Join("|", Regex.Split("a1b22c", @"\d+"))
say Regex.IsMatch("REPORT.TXT", @"\.txt$", IgnoreCase)
```

```output
66
number 66 at 0
number 7 at 24
order 66 on 23/12/2026, order 7 on 02/01/2027
a|b|c
True
```

- Looping over `Matches` needs `.Cast of Match()`. Without it each item is an `object`, which has no `Groups` or `Value`.
- When the text to search for comes from a user and is not a pattern, pass it through `Regex.Escape` first.
- A match that takes longer than a second raises `RegexMatchTimeoutException`, so a badly written pattern can't hang a script.

## Change upper and lower case

```rexx
title = "The Wind"
say title.ToUpper()
say title.ToLower()
```

```output
THE WIND
the wind
```

Both use the rules of the user's culture: in Turkish, `i` becomes `İ`. [`#culture`](../../language/source.md#directives) doesn't
change that. `ToUpperInvariant` and `ToLowerInvariant` give the same result on every machine.

## Compare without regard to case

`=` and the other comparisons look at case: `"a" = "A"` is false. To ignore case, say so with `OrdinalIgnoreCase`.

```rexx
say "ada" = "Ada"
say "ada".Equals("Ada", OrdinalIgnoreCase)

ages = Dictionary of (string, int)(StringComparer.OrdinalIgnoreCase)
ages["Ada"] = 36
say ages.ContainsKey("ADA")

names = ["b", "A", "a", "B"]
say string.Join(" ", names.Order(StringComparer.Ordinal))
say string.Join(" ", names.Order(StringComparer.OrdinalIgnoreCase))
say names.Distinct(StringComparer.OrdinalIgnoreCase).Count()
```

```output
False
True
True
A B a b
A a b B
2
```

- `<` and `>` compare character codes, so `Z` comes before `a`, and `é` after `z`.
- `Order()` without a comparer sorts as the user's culture does, so the order can differ between machines. `#culture` doesn't
	change it.

## Trim blanks and other characters

```rexx
padded = "  hi  "
say "[" || padded.Trim() || "]"
say "[" || padded.TrimStart() || "]"
say "[" || padded.TrimEnd() || "]"
say "xxhixx".Trim('x')
```

```output
[hi]
[hi  ]
[  hi]
hi
```

`Trim` takes characters to remove, in single quotes, not a word. To drop an ending such as `.txt`, test with `EndsWith` and cut
with `Substring`.

## Pad and line up in columns

`PadRight` and `PadLeft` fill up to a width. In a `$"…"` string, `{value,8}` puts a value at the right of 8 columns and
`{value,-8}` at the left.

```rexx
stock = [("tea", 3.5m, 4), ("coffee", 12m, 1)]
do (name, price, count) over stock
	say $"{name,-8}|{price,7:F2}|{count,3}"
end
say "Total".PadRight(10, '.') || "26"
say "7".PadLeft(3, '0')
```

```output
tea     |   3.50|  4
coffee  |  12.00|  1
Total.....26
007
```

A value longer than the width is written whole. Nothing is cut. The decimal point of `F2` is the user's own, as the next part
explains.

## Format numbers and dates

A format goes after a `:` in a hole, or as the argument of `ToString`. The formats are .NET's.

```rexx
#culture invariant

total = 1234567.891
born = DateTime(2026, 3, 4, 17, 5, 0)
say $"{total:N2}" $"{total:F0}" $"{0.25:P0}" $"{42:D5}" $"{255:X4}"
say $"{born:yyyy-MM-dd HH:mm}" $"{born:d MMMM}"
number = 42
say number.ToString("D5")
```

```output
1,234,567.89 1234568 25 % 00042 00FF
2026-03-04 17:05 4 March
00042
```

[`#culture`](../../language/source.md#directives) sets how holes and `say` write numbers and dates. Without it, the user's own
settings count, so a decimal point may be a comma. It doesn't reach .NET's methods: `total.ToString("N1")` keeps the user's
settings. Reading a number from text is in [conversions](../../language/conversions.md#reading-a-number-from-text).

## Repeat a character or a word

```rexx
say string('=', 20)
say string.Concat(Enumerable.Repeat("ab", 3))
```

```output
====================
ababab
```

`string('=', 20)` takes a `char`, in single quotes. A word is repeated with `Enumerable.Repeat`.

## Write text of several lines

Put three quotes on a line of their own, before and after. The blanks in front of the closing quotes are taken off every line.

```rexx
who = "Ada"
letter = $"""
	Dear {who},
	  your order has shipped.
	"""
say letter
say letter.Split('\n').Length

do line over letter.ReplaceLineEndings("\n").Split('\n')
	say "> " || line
end
```

```output
Dear Ada,
  your order has shipped.
2
> Dear Ada,
>   your order has shipped.
```

The text has the line ends of the script's file, `\r\n` if the file was saved with those. `ReplaceLineEndings("\n")` makes them
the same before you split or compare. [Raw strings](../../language/strings.md#raw-strings) have the rest, and `@"…"` strings may
span lines too.

## Work with characters and their codes

A `char` is one character, written between single quotes. A cast gives its code, and a cast back gives the character.

```rexx
say int('A') char(65)

do c over "a1"
	say c int(c) char.IsDigit(c) char.ToUpper(c)
end

say "a1b2".Count(lam ch to char.IsDigit(ch))
say string.Concat("abc".Reverse())
say "a😀b".Length
```

```output
65 A
a 97 False A
1 49 True 1
2
cba
4
```

A `string` counts UTF-16 units, so a character such as most emoji counts as two, and `Reverse` breaks it. `"abc"[0]` is a `char`:
compare it with `'a'`, not `"a"`.

## Turn text into bytes and back

`Encoding` turns text into the bytes a file or a protocol holds. `Convert` writes bytes as hex or Base64.

```rexx
bytes = Encoding.UTF8.GetBytes("héllo")
say bytes.Length Convert.ToHexString(bytes)
say Encoding.UTF8.GetString(bytes)

packed = Convert.ToBase64String(bytes)
say packed
say Encoding.UTF8.GetString(Convert.FromBase64String(packed))

say Encoding.Latin1.GetBytes("héllo").Length
say Encoding.Unicode.GetBytes("hi").Length
```

```output
6 68C3A96C6C6F
héllo
aMOpbGxv
héllo
5
4
```

- `Encoding.Unicode` is UTF-16.
- `Encoding.ASCII` turns a letter it doesn't have into `?`, without a word.
- Old Windows code pages, such as 1252, aren't there until the script registers them with
	`Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)`. That type needs a
	[grant](../../language/command.md#grants-a-script-asks-for): at a console `reqq` asks, and `a` settles it. It can also be
	[turned off](../../language/command.md#no-sandbox).

## Not covered here

- [Files and folders](files.md): reading and writing text in files, and their encodings.
- [Parsing text](../../language/parsing.md): every form of `parse`, and script arguments.
- [Strings and characters](../../language/strings.md): every way to write a string, and the escapes.
- [Numbers and dates](dates-and-numbers.md): arithmetic, rounding and time.
- [Collections](collections.md): sorting, grouping and counting.
- [Coming from Rexx](../from/rexx.md#built-in-functions): what to use for Rexx's text functions.

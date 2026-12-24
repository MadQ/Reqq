# From CSV to a report

This tutorial builds a script that turns a CSV file of sales into a table: what each region sold, month by month. It assumes
[What a log says](read-a-log.md), which shows how to read input line by line, count with a dictionary and give a script a file.

The finished script is [`samples/sales.reqq`](../../../samples/sales.reqq). This is a real run of it:

```text
> Get-Content sales.csv | reqq sales.reqq
Line 6 is not a sale: West,2026-13-01,10,bad date
Line 7 is not a sale: West,2026-02-11,abc,bad amount
Region           2026-01     2026-02       Total
North, coast    1,250.50       89.90    1,340.40
South             300.00    1,200.75    1,500.75
```

This is its `sales.csv`:

```text
region,date,amount,note
"North, coast",2026-01-15,1250.50,first
South,2026-01-20,300,
South,2026-02-02,"1,200.75",big
"North, coast",2026-02-10,89.90,"said ""ok"""
West,2026-13-01,10,bad date
West,2026-02-11,abc,bad amount
```

You need [the `reqq` command](../start/first-script.md). The script reads only what you pipe to it, so it needs no permission
for any file.

Save each step as `step.reqq` and its input, shown above it, as `step.txt`. Run `Get-Content step.txt | reqq step.reqq` in
PowerShell, or `reqq step.reqq < step.txt` in cmd.exe and bash.

## Find the columns by their names

The first line of a CSV file often names the columns. The script reads it first, and looks up where `date`, `region` and
`amount` are. Then the columns can be in any order, and others are ignored.

```text
region,date,amount,note
South,2026-01-20,300,
"North, coast",2026-01-15,1250.50,first
```

<!--
-- input: region,date,amount,note
-- input: South,2026-01-20,300,
-- input: "North, coast",2026-01-15,1250.50,first
-->
```rexx
parse pull header
columns = header.Split(',')
dateAt = Array.IndexOf(columns, "date")
regionAt = Array.IndexOf(columns, "region")
amountAt = Array.IndexOf(columns, "amount")
say dateAt regionAt amountAt

do forever
	parse pull line
	if line is null then leave
	values = line.Split(',')
	say values[regionAt] "|" values[amountAt]
end
```

```output
1 0 2
South | 300
"North | 2026-01-15
```

`Split` cuts a string at each comma, and `Array.IndexOf` gives the place of a value in an array, counted from 0, or `-1` when it isn't
there.

The last line of output is wrong. CSV puts a value that holds a comma in quotes, `"North, coast"`, and `Split` cuts it anyway.
Every value after it then moves one place to the right.

## Read values in quotes

A value in CSV is either plain, up to the next comma, or in quotes, where it may hold commas and where `""` stands for one
quote. A regular expression can say both. [`Regex.Matches`](read-a-log.md#make-like-errors-alike) gives every
part of a text that matches.

```text
2026-01-15,"North, coast",1250.50,"said ""ok"""
```

<!--
-- input: 2026-01-15,"North, coast",1250.50,"said ""ok"""
-->
```rexx
parse pull line
do value over fields(line)
	say "[" || value || "]"
end

procedure fields(line as string) as array of string
	return Regex.Matches("," || line, """,(?:"((?:[^"]|"")*)"(?=,|$)|([^,]*))""")
		.Select(lam m to m.Groups[1].Value.Replace("\"\"", "\"") || m.Groups[2].Value.Trim())
		.ToArray() -- its values are read by their places
end fields
```

```output
[2026-01-15]
[North, coast]
[1250.50]
[said "ok"]
```

The pattern, in a [raw string](../../language/lexical-structure.md#raw-strings) so that quotes need no escape, reads like this:

| Part | Means |
|---|---|
| `,` | a comma, where each value starts |
| `(?:` … `\|` … `)` | one of two forms, the first before the `\|` |
| `"((?:[^"]\|"")*)"` | a quote; then any number of characters that are no quote, or `""`; then a quote |
| `(?=,\|$)` | only if a comma or the end of the line comes next |
| `([^,]*)` | any number of characters that are no comma |

The parentheses around the inside of each form make a **group**, which keeps what matched: `Groups[1]` is a quoted value
without its quotes, and `Groups[2]` a plain one. One of them is empty, so joining them with `||` gives the value.

The line gets a comma in front, so that the first value starts with one like the others. `Replace` turns `""` into one quote,
and `Trim` takes the blanks off the ends of a plain value. [`lam m to …`](../../language/syntax.md#lambdas) is a small function
without a name.

### What this doesn't read

This is enough for many files, not all of CSV. Try your own file against this list:

- **A value with a line break inside quotes.** The script reads one line at a time. It may count the first as a sale and warn
	about the second, warn about both, or count both.
- **A quote that doesn't enclose the whole value**, as in `"A"junk`, `a, "b"` or `"A` with no closing quote. It is read as a plain
	value, quotes and all, and a comma inside cuts it.
- **An amount with a comma and no quotes**, as in `South,1,200.75`. The finished script refuses the line when
	this gives it a value too many. If the line also leaves out an empty last value, the count is right again, and the amount is
	read as `1` without a warning.
- **`1.200` for twelve hundred** is read as 1.2 without a warning.
- **A year with two digits**, as in `26-01-15`, is taken as the year 26, and `01-02-03` as the year 1. The heading shows
	`0026-01`.
- **Another separator**, such as the semicolon of many European files. Change the commas in the pattern, and the one put before
	the line. Such files often write a comma for decimals too: see [Make it your own](#make-it-your-own).
- **Column names in another case.** `Date` is not `date`, and the script stops.

## Read dates and amounts safely

Text from a file may not be what you expect. A line may be short, a date may name a month 13, and an amount may be `abc`.
Each of these raises an error where the script reads it. With
[`try … catch … end`](../../language/syntax.md#try-catch-and-finally), the script reports the line and goes on
to the next one.

```text
2026-01-15 1250.50
2026-13-01 10
2026-02-11 abc
2026-02-12
2026-02-13 12,50
```

<!--
-- input: 2026-01-15 1250.50
-- input: 2026-13-01 10
-- input: 2026-02-11 abc
-- input: 2026-02-12
-- input: 2026-02-13 12,50
-->
```rexx
#culture invariant

bad = 0
do forever
	parse pull line
	if line is null then leave
	try
		values = line.Split(' ')
		parse value values[0] with y as int "-" m as int "-" d as int
		if not Regex.IsMatch(values[1], @"^-?(\d+|\d{1,3}(,\d{3})+)(\.\d+)?$") then raise FormatException()
		parse value values[1] with amount as decimal
		day = DateOnly(y, m, d)
		say $"{day:yyyy-MM}" amount * 2
	catch e
		warn "Not a sale:" line
		bad += 1
	end
end
if bad > 0 then say bad "bad lines"
```

```output
2026-01 2501.00
Not a sale: 2026-13-01 10
Not a sale: 2026-02-11 abc
Not a sale: 2026-02-12
Not a sale: 2026-02-13 12,50
4 bad lines
```

The values here are separated by a blank, to keep the program short.

- `name as Type` in a `parse` template is a
	[typed target](../../language/parsing.md#targets-are-strings-unless-typed): the text is read as that type. A text that can't
	be read is an error, [RQ1012](../../diagnostics/RQ1012.md).
- A string in a template is what to split at. So `y as int "-" m as int "-" d as int` reads the three numbers of
	`2026-01-15`.
- `DateOnly(y, m, d)` makes a .NET date of them, and fails for a date that doesn't exist, such as a month 13.
- `decimal` is the .NET type for money: it holds `0.1` exactly. `amount * 2` shows that it is a number.
- A typed target takes a comma anywhere before the decimals, so `12,50` would be read as `1250`. `Regex.IsMatch` checks the form
	first: an optional `-`, then digits, either plain or in groups of three between commas, then optionally a point and digits.
	`raise FormatException()` raises an error of the script's own.
- The line `2026-02-12` has no second value, so `values[1]` fails.
- `catch e` takes any error from the lines between `try` and it.
- [`warn`](../../language/syntax.md#warn) writes to the error output, so the messages stay out of a report that goes to a file.

The finished script ends with `exit 1` when any line was bad, so that whatever ran it can tell: `$LASTEXITCODE` in PowerShell,
`$?` in bash, `%errorlevel%` in cmd.exe. See [exit codes](../../language/command.md#exit-code).

## Read and write numbers the same everywhere

A **culture** is how a language and country write numbers and dates. In Belgian Dutch, a comma comes before the decimals and a
point between thousands. Reqq writes values, and reads typed `parse` targets, in the culture of the machine, unless the script
says otherwise with [`#culture`](../../language/lexical-structure.md#directives).

```rexx
#culture nl-BE

parse value "1250.50" with price as decimal
say price
```

```output
125050
```

The point was taken as a separator of thousands, and nothing said so. A CSV file doesn't change with the machine that reads it,
so the script says `#culture invariant`: a fixed culture, with a point before the decimals. It must come before the first
instruction.

This is why the script reads with typed targets. .NET's own methods, such as `decimal.TryParse`, don't follow `#culture`: they
read in the machine's culture, so the same file could give other sums on another machine.

## Add up by region and month

The report needs one sum for each region and month. A dictionary's key can be a **tuple**, two or more values held together, so
the key is the pair of region and month.

```text
North 2026-01 1250.50
South 2026-01 300
South 2026-02 1200.75
South 2026-01 99
```

<!--
-- input: North 2026-01 1250.50
-- input: South 2026-01 300
-- input: South 2026-02 1200.75
-- input: South 2026-01 99
-->
```rexx
#culture invariant

sales = Dictionary of ((string, string), decimal) default 0
do forever
	parse pull line
	if line is null then leave
	parse var line region month amount as decimal
	sales[(region, month)] += amount
end

months = sales.Keys.Select(.Item2).Distinct().Order().ToArray() -- sorted once, not for each region
regions = sales.Keys.Select(.Item1).Distinct().Order(StringComparer.Ordinal)
do region over regions
	do month over months
		say region month sales[(region, month)]
	end
end
```

```output
North 2026-01 1250.50
North 2026-02 0
South 2026-01 399
South 2026-02 1200.75
```

- `Dictionary of ((string, string), decimal)` has a pair of strings as its key. The double parentheses say that the pair is one
	type. With `default 0`, a month without a sale reads as `0`.
- `.Item1` and `.Item2` are the first and second value of a tuple. `Distinct` keeps one of each, and `Order` sorts them.
- LINQ works out its results anew each time they are used, and `months` is used for every region: `ToArray` sorts them once.
	`regions` is used once here, so it needs none.

## Line up the columns

The last part writes the table. `PadRight` adds blanks to a string up to a length, so every region takes the same width.
In an interpolated string, `{value,12}` right-aligns a value in 12 columns.

```rexx
#culture invariant

sales = [("North, coast", 1250.5m), ("South", 300m)]
width = sales.Select(.Item1).Append("Region").Max(.Length)
say "Region".PadRight(width) || $"{"2026-01",12}"
do (region, sold) over sales
	say region.PadRight(width) || $"{sold,12:N2}"
end
```

```output
Region           2026-01
North, coast    1,250.50
South             300.00
```

`width` is the length of the longest name, the heading `Region` included. `N2` writes a number with two decimals and a comma
between thousands. A number too wide for its 12 columns isn't cut. It pushes the rest of its line to the right, and one that
fills all 12 or more touches what is before it.

## The whole script

<!-- from: samples/sales.reqq -->
```rexx
-- sales: a CSV file of sales as a report: what each region sold, by month.
--
--   Get-Content sales.csv | reqq sales.reqq
--
-- The first line names the columns. It uses these three, in any order, and ignores others:
--
--   date,region,amount
--   2026-01-15,"North, coast",1250.50

-- A CSV file writes 1250.50 the same everywhere, whatever the language of the machine. 'parse' reads numbers, and 'say' writes
-- them, as this says.
#culture invariant

parse pull header
if header is null then do
	warn "There is nothing to read."
	exit 1
end
columns = fields(header)
dateAt = Array.IndexOf(columns, "date")
regionAt = Array.IndexOf(columns, "region")
amountAt = Array.IndexOf(columns, "amount")
if dateAt < 0 or regionAt < 0 or amountAt < 0 then do
	warn "The first line must name the columns date, region and amount."
	exit 1
end

sales = Dictionary of ((string, string), decimal) default 0
number = 1
bad = 0
do forever
	parse pull line
	if line is null then leave
	number += 1
	if line.Trim() = "" then iterate

	-- A line with a value too many or too few, or one that cannot be read as what it should be, is no sale.
	try
		values = fields(line)
		if values.Length <> columns.Length then raise FormatException()
		parse value values[dateAt] with y as int "-" m as int "-" d as int
		-- 'parse' takes a comma anywhere before the decimals: it would read 12,50 as 1250.
		if not Regex.IsMatch(values[amountAt], @"^-?(\d+|\d{1,3}(,\d{3})+)(\.\d+)?$") then raise FormatException()
		parse value values[amountAt] with amount as decimal
		sales[(values[regionAt], $"{DateOnly(y, m, d):yyyy-MM}")] += amount
	catch e
		warn "Line" number "is not a sale:" line
		bad += 1
	end
end

months = sales.Keys.Select(.Item2).Distinct().Order().ToArray() -- sorted once, not for each region
regions = sales.Keys.Select(.Item1).Distinct().Order(StringComparer.Ordinal)
width = regions.Append("Region").Max(.Length)

heading = "Region".PadRight(width)
do month over months
	heading ||= $"{month,12}"
end
say heading || $"{"Total",12}"

do region over regions
	row = region.PadRight(width)
	total = 0m
	do month over months
		sold = sales[(region, month)]
		row ||= $"{sold,12:N2}"
		total += sold
	end
	say row || $"{total,12:N2}"
end
if bad > 0 then exit 1

-- The values of a line of CSV. One in quotes may hold commas, and "" in it is a quote. The comma put before the line gives
-- each value one to start with.
procedure fields(line as string) as array of string
	return Regex.Matches("," || line, """,(?:"((?:[^"]|"")*)"(?=,|$)|([^,]*))""")
		.Select(lam m to m.Groups[1].Value.Replace("\"\"", "\"") || m.Groups[2].Value.Trim())
		.ToArray() -- its values are read by their places
end fields
```

It puts the parts together. It stops with `exit 1` when there is no header or a column is missing, skips blank lines, and counts
the lines so that a message can say which one is bad. One check is new: a line with another number of values than the first line
is no sale either, and goes to the same `catch`.

Run it like the log script. In PowerShell, `Get-Content sales.csv | reqq sales.reqq`; in cmd.exe and bash,
`reqq sales.reqq < sales.csv`. For names with letters outside ASCII, see
[what Windows PowerShell 5.1 needs](read-a-log.md#give-it-a-file).

## Make it your own

**Other columns.** Change the names given to `Array.IndexOf`. To group by product, read a `product` column and use it in place of
`region`.

**By year.** In `$"{DateOnly(y, m, d):yyyy-MM}"`, write `yyyy` in place of `yyyy-MM`.

**A comma for decimals.** The script refuses `12,50`. If your file writes that for twelve and a half, change two lines: name
the file's culture after `#culture`, and swap the point and the comma in the amount's pattern. The report is then written that
way too. This tries both:

```rexx
#culture nl-BE

do text over ["12,50", "1.250,50", "1,250.50"]
	if Regex.IsMatch(text, @"^-?(\d+|\d{1,3}(\.\d{3})+)(,\d+)?$") then do
		parse value text with amount as decimal
		say amount
	end
	else say "Refused:" text
end
```

```output
12,50
1250,50
Refused: 1,250.50
```

Such a file usually separates its values with semicolons. In `fields`, write `;` for each of the three commas in the pattern and
for the one put before the line.

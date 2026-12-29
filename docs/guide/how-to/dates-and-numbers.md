# Dates, numbers and money

Short answers for working with numbers, money, dates and durations. Dates and numbers are .NET's own, so their methods work.

By default, `say` writes a number or a date as the machine's culture does: `1.5` on one machine is `1,5` on another. The samples
start with `#culture invariant` where that matters, so that they write the same everywhere. Use it too for output that another
program reads. It does not change .NET's own methods, such as `ToString` and `Parse`, which keep the machine's culture
([culture](../../language/conversions.md#culture)).

## Read a whole number from text safely

`int.TryParse` with its last argument left out gives the number, or null when the text is not one.

```rexx
do text over ["42", "1,000", "forty"]
	number = int.TryParse(text)
	if number is null
	then say text "is not a whole number"
	else say text "is" number
end
```

```output
42 is 42
1,000 is not a whole number
forty is not a whole number
```

To use a default in place of a bad value, write `int.TryParse(text) default 8080`. When a bad value
should end the script, a cast is shorter: `int("42")` reads it, and is an error for text that is no number
([RQ1012](../../diagnostics/RQ1012.md)).

## Read a number with a fraction

A typed [`parse`](../../language/parsing.md) target reads in the script's culture, so `#culture` settles what the decimal
separator is.

```rexx
#culture invariant
do text over ["12.50", "twelve", "12,50"]
	try
		parse value text with price as decimal
		say text "is" price
	catch as ReqqException
		say text "is not a price"
	end
end
```

```output
12.50 is 12.50
twelve is not a price
12,50 is 1250
```

Look at the last line. In the invariant culture, a comma separates thousands, and it is read wherever it stands. If your text
uses a decimal comma, name a culture that does, such as `#culture nl-BE`.

## Divide without losing the fraction

`/` on two whole numbers drops the fraction. Make one side a `double` or a `decimal`.

```rexx
#culture invariant
sum = 7
count = 2
say sum / count
say sum % count
say sum / 2.0
say decimal(sum) / count
```

```output
3
1
3.5
3.5
```

`%` gives the remainder. For what dividing by zero does, see [division](../../language/numbers.md#division).

## Round a number

`Math.Round` takes a half to the even neighbor. Add `MidpointRounding.AwayFromZero` to round halves
away from zero, as people do on paper: 2.5 becomes 3, and -2.5 becomes -3.

```rexx
#culture invariant
say Math.Round(2.5) Math.Round(3.5)
say Math.Round(2.5, MidpointRounding.AwayFromZero)
say Math.Round(2.675m, 2) Math.Round(2.675, 2)
say Math.Floor(2.7) Math.Ceiling(2.2) Math.Truncate(-2.7)
say int(2.7)
```

```output
2 4
3
2.68 2.67
2 3 -2
2
```

- `2.675` as a `double` is stored as a little less than 2.675, so it rounds down. A `decimal` (the `m`) holds it exactly.
- `int` cuts the fraction off. It does not round.

## Calculate with money

Use `decimal`: write `m` after a number. A `double` can't hold most decimal fractions exactly.

```rexx
#culture invariant
say 0.1 + 0.2
say 0.1m + 0.2m
total = 19.99m * 3
tax = Math.Round(total * 0.21m, 2, MidpointRounding.AwayFromZero)
say total tax total + tax
share = Math.Round(100m / 3, 2)
say share share 100m - share * 2
```

```output
0.30000000000000004
0.3
59.97 12.59 72.56
33.33 33.33 33.34
```

- Round where your rules say to, and say how: tax rules often ask for `AwayFromZero`.
- When you split a sum, give the last share what is left, so that the shares add up.
- A `decimal` and a `double` don't mix: `19.99m * 0.21` is an error before the script runs
	([RQ0105](../../diagnostics/RQ0105.md)).

## Show a percentage

The format `P1` multiplies by 100, adds the percent sign and keeps one decimal.

```rexx
#culture invariant
done = 37
all = 120
say $"{done / double(all):P1}"
say $"{100.0 * done / all:F1}%"
say 200m * 15 / 100
```

```output
30.8 %
30.8%
30
```

Without `double`, `done / all` would be 0. The last line is 15% of 200.

## Write thousands separators and fixed widths

Put a format after `:` in an [interpolated string](../../language/strings.md#interpolated-strings), and a width after `,`.

```rexx
#culture invariant
say $"{1234567.891:N2}"
say $"{1234567.891:N0}"
say $"[{1234.5,10:N1}]"
say $"{7:D4}"
```

```output
1,234,567.89
1,234,568
[   1,234.5]
0007
```

## Get today and now

`DateTime.Today` is today at midnight, `DateTime.Now` the date and time, and `DateTime.UtcNow` the time in UTC.

```rexx
now = DateTime.Now
today = DateOnly.FromDateTime(now)
say today.Year >= 2026
say now >= DateTime.Today
say DateTime.UtcNow.Kind
```

```output
True
True
Utc
```

`DateOnly` is a date without a time, and `TimeOnly` a time without a date. Use UTC for times that you store or compare across
machines.

## Write a date in a format

```rexx
#culture invariant
day = DateOnly(2026, 3, 14)
time = DateTime(2026, 3, 14, 9, 5, 7)
say day
say $"{day:yyyy-MM-dd}"
say $"{day:dddd d MMMM yyyy}"
say $"{time:yyyy-MM-dd HH:mm:ss}"
say $"{time:yyyyMMdd-HHmmss}"
```

```output
03/14/2026
2026-03-14
Saturday 14 March 2026
2026-03-14 09:05:07
20260314-090507
```

`MM` is the month and `mm` the minutes. Without `#culture`, the names of days and months, and what `/` and `:` stand for,
follow the machine. So does `day.ToString("d MMMM yyyy")`, whatever `#culture` says.

## Read a date from text

A typed `parse` target reads a date in the script's culture. `TryParseExact` reads one written in a format you name, and gives
null when the text does not fit.

```rexx
#culture invariant
parse value "2026-03-14" with due as DateOnly
say due
say DateOnly.TryParseExact("14.03.2026", "dd.MM.yyyy")
say DateOnly.TryParseExact("31.02.2026", "dd.MM.yyyy") is null
```

```output
03/14/2026
03/14/2026
True
```

In the format you give `TryParseExact`, `/` means the machine's date separator, whatever `#culture` says. To mean the character itself, put it in single quotes: `"dd'/'MM'/'yyyy"`.

## Add days, and count the days between

The `Add` methods give a new date. For the days between two dates, subtract their day numbers.

```rexx
#culture invariant
start = DateOnly(2026, 3, 14)
deadline = DateOnly(2026, 12, 25)
say start.AddDays(30)
say start.AddDays(-7)
say start.AddMonths(1)
say deadline.DayNumber - start.DayNumber
say deadline > start
```

```output
04/13/2026
03/07/2026
04/14/2026
286
True
```

Subtracting one `DateTime` from another counts time, not calendar days: from 23:00 to 01:00 the next day is 2 hours, and its
`Days` is 0.

## Find the day of the week

```rexx
#culture invariant
day = DateOnly(2026, 3, 14)
say day.DayOfWeek
say day.DayOfWeek = DayOfWeek.Saturday or day.DayOfWeek = DayOfWeek.Sunday
monday = day.AddDays((int(DayOfWeek.Monday) - int(day.DayOfWeek) + 7) % 7)
say $"{monday:yyyy-MM-dd}"
```

```output
Saturday
True
2026-03-16
```

The last part finds the first Monday on or after the date.

## Work with a duration

A duration is a `TimeSpan`. You get one from the `From` methods, or by subtracting one `DateTime` from another.

```rexx
#culture invariant
worked = DateTime(2026, 3, 14, 17, 30, 0) - DateTime(2026, 3, 14, 9, 0, 0)
say worked
say worked.TotalMinutes
say $"{worked.Hours}h {worked.Minutes}m"
long_trip = TimeSpan.FromHours(50)
say long_trip
say long_trip.Days long_trip.Hours long_trip.TotalHours
```

```output
08:30:00
510
8h 30m
2.02:00:00
2 2 50
```

`Hours` is the part left after whole days. `TotalHours` is the whole duration.

## Time how long something takes

A `Stopwatch` measures elapsed time. Unlike the clock, it does not jump when the clock is set.

`Stopwatch` needs a grant. At a console `reqq` asks: press `a`, and it does not ask about that for this script again
([first script](../start/first-script.md#read-a-file)).

> [!TIP]
> **Too strict for you? Turn it off.**
>
> To run your own scripts without any question, see [No sandbox](../../language/command.md#no-sandbox).

<!--
-- grant: System.Diagnostics.Stopwatch
-->
```rexx
use System.Diagnostics.Stopwatch

watch = Stopwatch.StartNew()
total = 0
do i = 1 to 1000
	total += i
end
watch.Stop()
say total
say watch.Elapsed > TimeSpan.Zero
```

```output
500500
True
```

`watch.ElapsedMilliseconds` gives the time as a whole number.

## Use hexadecimal and binary

Write `0x` or `0b` in front of a number. The formats `X` and `B` write one, and `Convert.ToInt32` reads text in base 16 or 2.

```rexx
say 0xFF 0b1010
say $"{255:X}" $"{255:X4}" $"{10:B8}"
say Convert.ToInt32("FF", 16) Convert.ToInt32("1010", 2)
```

```output
255 10
FF 00FF 00001010
255 10
```

`Convert.ToInt32` throws a `FormatException` for text that is not a number in that base.

## Pick a random number

`Random.Shared.Next(1, 7)` gives a number from 1 to 6: the second number is not included. `Random` needs a grant, which you give
as above.

<!--
-- grant: System.Random
-->
```rexx
use System.Random

die = Random.Shared.Next(1, 7)
say die >= 1 and die <= 6

colors = ["red", "green", "blue"]
say colors.Contains(colors[Random.Shared.Next(colors.Length)])

first = Random(42)
second = Random(42)
say first.Next(100) = second.Next(100)
```

```output
True
True
True
```

Two generators made with the same seed give the same numbers, which helps in a test. For passwords and keys, don't use
`Random`: use .NET's `System.Security.Cryptography.RandomNumberGenerator`. It is in a library of its own, so to grant it on
the command line, name that too: `--allow "System.Security.Cryptography.RandomNumberGenerator, System.Security.Cryptography"`.

## Not covered here

- Every way to write a number, and what happens on overflow: [numbers](../../language/numbers.md).
- Turning one type into another: [conversions and casts](../../language/conversions.md).
- Why nothing is rounded silently: [numbers, explained](../concepts/numbers.md).
- Taking a line apart into several typed values: [parsing](../../language/parsing.md).
- Formatting and joining text: [text](text.md).

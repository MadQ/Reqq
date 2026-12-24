# A guessing game

This tutorial builds a game: the script picks a number, and you guess it, told after each try to go higher or lower. It is the
first tutorial, so it goes slowly: input, a loop, a choice between cases, and what to do with an answer that is no number.

The finished script is [`samples/guess.reqq`](../../../samples/guess.reqq). This is a real run of it. The lines that are a number
or `fifty` were typed:

```text
> reqq --allow System.Random guess.reqq
I have a number from 1 to 100. What is it?
50
Higher.
fifty
That is not a number I know.
75
Higher.
88
Higher.
94
Lower.
91
Lower.
89
Higher.
90
Yes! Tries: 8
```

You need [the `reqq` command](../start/first-script.md) and some experience with scripting. Save each program as `guess.reqq`,
run `reqq guess.reqq`, and type your answers. The number is 42 until the last step, so you know what to expect. Under each
program is what the script writes for the answers named above it, without the answers themselves.

## Ask for a number

Start with one question and one answer. Here the answer typed is `42`:

<!--
-- input: 42
-->
```rexx
secret = 42
say "I have a number from 1 to 100. What is it?"

parse pull answer .
guess = int.Parse(answer)
if guess = secret
then say "Yes!"
else say "No."
```

```output
I have a number from 1 to 100. What is it?
Yes!
```

- `secret = 42` creates a variable. There is nothing to declare, and it holds whole numbers from then on.
- [`say`](../../language/syntax.md#instructions) writes a line.
- [`parse pull`](../../language/parsing.md#input-lines) reads a line that you type. `answer` gets its first word, and the `.`
	throws the rest away, so `42 please` counts as `42`.
- `answer` is text. `int.Parse` is .NET's method that reads a number out of text. Reqq never does that for you, and it won't
	compare text with a number.
- [`if … then … else`](../../language/syntax.md#if) picks one of two lines. `=` compares here; in `secret = 42` it assigns.

## Ask again

One try is not a game. A loop asks until the answer is right. Type `50`, `25` and `42`:

<!--
-- input: 50
-- input: 25
-- input: 42
-->
```rexx
secret = 42
say "I have a number from 1 to 100. What is it?"

do forever
	parse pull answer .
	guess = int.Parse(answer)
	if guess = secret then leave
	say "No. Again."
end
say "Yes!"
```

```output
I have a number from 1 to 100. What is it?
No. Again.
No. Again.
Yes!
```

[`do forever … end`](../../language/do.md#forever-and-while) runs its lines over and over. `leave` jumps out of the loop, to the
line after its `end`.

## Higher or lower

Now there are three cases: too low, too high, and right. [`select`](../../language/syntax.md#select) runs the first `when` whose
condition is true, and `otherwise` when none is. Type `50`, `25` and `42` again:

<!--
-- input: 50
-- input: 25
-- input: 42
-->
```rexx
secret = 42
say "I have a number from 1 to 100. What is it?"

do forever
	parse pull answer .
	guess = int.Parse(answer)
	select
		when guess < secret then say "Higher."
		when guess > secret then say "Lower."
		otherwise
			say "Yes!"
			leave
	end
end
```

```output
I have a number from 1 to 100. What is it?
Lower.
Higher.
Yes!
```

A `then` takes one instruction, and `otherwise` takes all the lines up to the `end` of the `select`. The `leave` leaves the loop,
not only the `select`.

## Cope with an answer that is no number

Type `fifty` at the script above, and it stops with an error:

```text
guess.reqq(6,2): error FormatException: The input string 'fifty' was not in a correct format.
```

`int.Parse` has no number to give. .NET has a second method, `int.TryParse`, that says whether it worked. In Reqq you call it
with the text alone, and get the number, or `null` when there is none. `null` means "no value". This is called a try-call. Type
`50`, `fifty` and `42`:

<!--
-- input: 50
-- input: fifty
-- input: 42
-->
```rexx
secret = 42
say "I have a number from 1 to 100. What is it?"

do forever
	parse pull answer .
	guess = int.TryParse(answer)
	select
		when guess is null then say "That is not a number I know."
		when guess < secret then say "Higher."
		when guess > secret then say "Lower."
		otherwise
			say "Yes!"
			leave
	end
end
```

```output
I have a number from 1 to 100. What is it?
Lower.
That is not a number I know.
Yes!
```

Test for it with `is null`, and do that **first**. A `null` is neither lower nor higher than 42, so without that line it would
fall through to `otherwise`, and `fifty` would win the game.

## Let the player give up

So far the only ways out are the right number and Ctrl+C. An empty line is a good way to say "I give up". Type `50`, then press
Enter on an empty line:

<!--
-- input: 50
-- input:
-->
```rexx
secret = 42
say "I have a number from 1 to 100. What is it?"

do forever
	parse pull answer .
	if answer = "" then do
		say "It was" secret || "."
		leave
	end

	guess = int.TryParse(answer)
	select
		when guess is null then say "That is not a number I know."
		when guess < secret then say "Higher."
		when guess > secret then say "Lower."
		otherwise
			say "Yes!"
			leave
	end
end
```

```output
I have a number from 1 to 100. What is it?
Lower.
It was 42.
```

- `if … then do … end` runs several lines when the condition is true.
- `""` is the empty text.
- A blank between values joins them with a blank, and `||` joins them with none, so the period sits against the number.

`answer` also reads as empty when the input runs out, as when the answers are piped in from a file, so the game ends there too.
The program before this one would ask forever.

## Count the tries

A loop can count its passes. Type `50`, `fifty`, `25` and `42`:

<!--
-- input: 50
-- input: fifty
-- input: 25
-- input: 42
-->
```rexx
secret = 42
say "I have a number from 1 to 100. What is it?"

do tries = 1 by 1
	parse pull answer .
	if answer = "" then do
		say "It was" secret || "."
		leave
	end

	guess = int.TryParse(answer)
	select
		when guess is null then say "That is not a number I know."
		when guess < secret then say "Higher."
		when guess > secret then say "Lower."
		otherwise
			say "Yes! Tries:" tries
			leave
	end
end
```

```output
I have a number from 1 to 100. What is it?
Lower.
That is not a number I know.
Higher.
Yes! Tries: 4
```

`do tries = 1 by 1` sets `tries` to 1 and adds 1 after each pass. With no `to` limit, it [counts](../../language/do.md#counting)
until something leaves the loop. An answer that is no number counts as a try too.

## Pick a secret number

A game with 42 in it is won once. .NET's `Random` picks numbers, and it is not among the types a script may use without asking.
A script can say at the top what it needs, with [`use`](../../language/syntax.md#use), so that `reqq` asks for all of it at once. This program picks a number and checks
that it is in range:

<!--
-- grant: System.Random
-->
```rexx
use System.Random

secret = Random.Shared.Next(1, 101)
say secret >= 1 and secret <= 100
```

```output
True
```

`Random.Shared.Next(1, 101)` gives a number from 1 up to, but not including, 101.

Run it at a console, and before anything happens `reqq` asks:

```text
reqq: C:\Scripts\guess.reqq asks for more than a script may use by default:
  System.Random
Say yes only to a script you trust: with access to files, it can do anything you can.
Allow it? [o]nce, [a]lways for this script, [N]o:
```

Type `a` and press Enter, and it doesn't ask again for this script; `o` allows one run. That yes is a **grant**. The question is the same for
every type, so its warning speaks of files although `Random` reaches none. Too strict for you?
[Turn it off](../../language/command.md#no-sandbox).

You can give the grant on the command line instead: `reqq --allow System.Random guess.reqq`. Where `reqq` can't ask and the
option is missing, the script doesn't run, and `reqq` names the option:

```text
guess.reqq(1,5): error RQ0177: The script needs 'System.Random', which its host did not grant; the host decides which .NET types a script may use.
reqq: to grant what the script needs, run it with --allow System.Random
```

## The whole script

One more change: the highest number gets a name. A [`constant`](../../language/syntax.md#constants) can't be assigned again, and
the message and the pick both use it, so they can't disagree.

<!-- from: samples/guess.reqq -->
```rexx
-- guess: a number guessing game. An empty line gives up.

use System.Random

constant Highest = 100

secret = Random.Shared.Next(1, Highest + 1)
say "I have a number from 1 to" Highest || ". What is it?"

do tries = 1 by 1
	parse pull answer .
	if answer = "" then do
		say "It was" secret || "."
		leave
	end

	guess = int.TryParse(answer)
	select
		when guess is null then say "That is not a number I know."
		when guess < secret then say "Higher."
		when guess > secret then say "Lower."
		otherwise
			say "Yes! Tries:" tries
			leave
	end
end
```

The line that starts with `--` is a comment.

## Make it your own

**A harder game.** Change `Highest` to `1000`.

**A limit on the tries.** Give the loop a `to`. The line after the loop then runs when the tries are used up. So a
right answer and an empty line must both end the script, with `exit`, instead of leaving the loop: change both `leave`s. The idea
on its own, with a fixed number, and `1`, `2` and `3` typed:

<!--
-- input: 1
-- input: 2
-- input: 3
-->
```rexx
secret = 42
do tries = 1 to 3
	parse pull answer .
	if int.TryParse(answer) = secret then do
		say "Yes!"
		exit
	end
	say "No."
end
say "Out of tries. It was" secret || "."
```

```output
No.
No.
No.
Out of tries. It was 42.
```

If a script of yours does something you didn't expect, see [when something goes wrong](../start/when-it-goes-wrong.md).

# Conditions: `if` and `select`

## `if`

`if condition then clause [else clause]`. `then` and `else` may each start a new line, and the
clause after them may too. `else` may follow the `then` clause on the same line. An `else` goes
with the nearest `if`.

```rexx
a = 5
if a > 0 then say "positive"
else say "not positive"

if a > 0
then say "positive"

if a > 0 then do
	say "positive"
end
else say "not positive"
```

## `select`

```rexx
n = 3
select
	when n < 0 then say "negative"
	when n = 0
	then say "zero"
	otherwise
		say "positive"
end
```

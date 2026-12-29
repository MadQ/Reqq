# Diagnostics

Every diagnostic Reqq reports has an ID and a page here. A warning or an info can be [turned off](../language/source.md#turning-a-warning-off).

| ID | Title | Severity |
|---|---|---|
| [RQ0001](RQ0001.md) | Unexpected character | error |
| [RQ0002](RQ0002.md) | Unterminated string | error |
| [RQ0003](RQ0003.md) | Unterminated character literal | error |
| [RQ0004](RQ0004.md) | Empty character literal | error |
| [RQ0005](RQ0005.md) | Too many characters in character literal | error |
| [RQ0006](RQ0006.md) | Invalid escape sequence | error |
| [RQ0007](RQ0007.md) | Unterminated comment | error |
| [RQ0008](RQ0008.md) | Invalid numeric literal | error |
| [RQ0009](RQ0009.md) | Invalid string suffix | error |
| [RQ0010](RQ0010.md) | Invalid hex string | error |
| [RQ0011](RQ0011.md) | Invalid binary string | error |
| [RQ0012](RQ0012.md) | Unescaped closing brace in interpolated string | error |
| [RQ0013](RQ0013.md) | Too many braces in raw interpolated string | error |
| [RQ0014](RQ0014.md) | Too many closing quotes in raw string | error |
| [RQ0015](RQ0015.md) | Multi-line raw string must start on a new line | error |
| [RQ0016](RQ0016.md) | Closing quotes of a raw string must be on their own line | error |
| [RQ0017](RQ0017.md) | Interpolated strings nested too deeply | error |
| [RQ0018](RQ0018.md) | Invalid interpolated string prefix | error |
| [RQ0019](RQ0019.md) | Expected something | error |
| [RQ0020](RQ0020.md) | Unexpected token after a complete clause | error |
| [RQ0021](RQ0021.md) | Keyword in the wrong case | error |
| [RQ0022](RQ0022.md) | Not an instruction | error |
| [RQ0023](RQ0023.md) | Invalid assignment target | error |
| [RQ0024](RQ0024.md) | `==` is not an operator | error |
| [RQ0025](RQ0025.md) | Keyword without a block | error |
| [RQ0026](RQ0026.md) | Block without `end` | error |
| [RQ0027](RQ0027.md) | `end` names another block | error |
| [RQ0028](RQ0028.md) | `catch` or `finally` outside a `try` | error |
| [RQ0029](RQ0029.md) | Blank around `.` | error |
| [RQ0030](RQ0030.md) | Not supported yet | error |
| [RQ0031](RQ0031.md) | A directive after the first clause | error |
| [RQ0032](RQ0032.md) | A directive that takes `on` or `off` | error |
| [RQ0033](RQ0033.md) | `do until` at the top | error |
| [RQ0034](RQ0034.md) | Nested too deeply | error |
| [RQ0035](RQ0035.md) | `try` without `catch` or `finally` | error |
| [RQ0036](RQ0036.md) | `arg` or `pull` alone | error |
| [RQ0037](RQ0037.md) | Parse target that is not a variable | error |
| [RQ0038](RQ0038.md) | Comma between templates outside `parse arg` | error |
| [RQ0039](RQ0039.md) | `address` without a command | error |
| [RQ0040](RQ0040.md) | `use` after the first instruction | error |
| [RQ0041](RQ0041.md) | Not a directive | error |
| [RQ0042](RQ0042.md) | Constant or read-only variable without a value | error |
| [RQ0043](RQ0043.md) | `end while` or `end until` on a block that is not a loop | error |
| [RQ0044](RQ0044.md) | `end while` or `end until` without a condition | error |
| [RQ0045](RQ0045.md) | `requires` after the first instruction | error |
| [RQ0046](RQ0046.md) | No module can be loaded here | error |
| [RQ0047](RQ0047.md) | Module not found | error |
| [RQ0048](RQ0048.md) | `#culture` in a module | error |
| [RQ0049](RQ0049.md) | Two strings touch | warning |
| [RQ0050](RQ0050.md) | A raw string's line indented less than its closing quotes | error |
| [RQ0051](RQ0051.md) | Module refused | error |
| [RQ0052](RQ0052.md) | Name that could never be read | error |
| [RQ0053](RQ0053.md) | No library can be loaded here | error |
| [RQ0054](RQ0054.md) | Library not found | error |
| [RQ0055](RQ0055.md) | Library not loaded | error |
| [RQ0056](RQ0056.md) | No package can be loaded here | error |
| [RQ0057](RQ0057.md) | Package not found | error |
| [RQ0058](RQ0058.md) | Package not loaded | error |
| [RQ0059](RQ0059.md) | A package in two versions | error |
| [RQ0060](RQ0060.md) | A `#warn` that is not whole | error |
| [RQ0061](RQ0061.md) | Not the ID of a warning | error |

RQ0001–RQ0099 come from the lexer and the parser; RQ0100–RQ0999 from the binder; RQ1000–RQ8999
are run-time errors, thrown as `ReqqException` while a script runs; RQ9000 and up are the tools'
own, for what is not Reqq: the REPL's meta-commands and what its session keeps between entries,
and the `reqq` command's command line. An error both tools report for the same reason, a type that
cannot be granted or a script that cannot be read, has one ID.

| ID | Title | Severity |
|---|---|---|
| [RQ0100](RQ0100.md) | Not declared or assigned | error |
| [RQ0101](RQ0101.md) | Unknown type | error |
| [RQ0102](RQ0102.md) | Cannot convert | error |
| [RQ0103](RQ0103.md) | Parameter needs a type | error |
| [RQ0104](RQ0104.md) | Already declared | error |
| [RQ0105](RQ0105.md) | Operator not defined | error |
| [RQ0106](RQ0106.md) | `+` does not concatenate | error |
| [RQ0107](RQ0107.md) | `= null` | error |
| [RQ0108](RQ0108.md) | Constant does not fit | error |
| [RQ0109](RQ0109.md) | Division by a constant zero | error |
| [RQ0110](RQ0110.md) | No such procedure | error |
| [RQ0111](RQ0111.md) | Wrong number of arguments | error |
| [RQ0112](RQ0112.md) | Procedure already declared | error |
| [RQ0113](RQ0113.md) | `return` needs a value | error |
| [RQ0114](RQ0114.md) | Return type needed before it is known | error |
| [RQ0115](RQ0115.md) | Not inside a loop | error |
| [RQ0116](RQ0116.md) | No loop of that name | error |
| [RQ0117](RQ0117.md) | Exposed variable never assigned | error |
| [RQ0118](RQ0118.md) | No value | error |
| [RQ0119](RQ0119.md) | Cannot infer a type from null | error |
| [RQ0120](RQ0120.md) | No such label in reach | error |
| [RQ0121](RQ0121.md) | `jump` to a block's label | error |
| [RQ0122](RQ0122.md) | Label already declared | error |
| [RQ0123](RQ0123.md) | Never null | error |
| [RQ0124](RQ0124.md) | Not all paths return a value | error |
| [RQ0125](RQ0125.md) | Default value not constant | error |
| [RQ0126](RQ0126.md) | Required parameter after an optional one | error |
| [RQ0127](RQ0127.md) | Ambiguous operator | error |
| [RQ0128](RQ0128.md) | Constant required | error |
| [RQ0129](RQ0129.md) | Unknown member | error |
| [RQ0130](RQ0130.md) | No matching overload | error |
| [RQ0131](RQ0131.md) | Ambiguous call | error |
| [RQ0132](RQ0132.md) | Ambiguous type name | error |
| [RQ0133](RQ0133.md) | Type not granted | error |
| [RQ0134](RQ0134.md) | Method not called | error |
| [RQ0135](RQ0135.md) | Static member through a value | error |
| [RQ0136](RQ0136.md) | Instance member through a type | error |
| [RQ0137](RQ0137.md) | Read-only member | error |
| [RQ0138](RQ0138.md) | Changing a copy | error |
| [RQ0139](RQ0139.md) | Cannot make an object | error |
| [RQ0140](RQ0140.md) | Not a value | error |
| [RQ0141](RQ0141.md) | Wrong number of type arguments | error |
| [RQ0142](RQ0142.md) | Type arguments break a constraint | error |
| [RQ0143](RQ0143.md) | Not indexable | error |
| [RQ0144](RQ0144.md) | Not a method | error |
| [RQ0145](RQ0145.md) | A cast cannot read this type from text | error |
| [RQ0146](RQ0146.md) | Not a collection | error |
| [RQ0147](RQ0147.md) | A lambda parameter needs a type | error |
| [RQ0148](RQ0148.md) | A lambda where no delegate is expected | error |
| [RQ0149](RQ0149.md) | A lambda with the wrong number of parameters | error |
| [RQ0150](RQ0150.md) | A lambda parameter of the wrong type | error |
| [RQ0151](RQ0151.md) | A value returned from a lambda that returns nothing | error |
| [RQ0152](RQ0152.md) | A value as the body of a lambda that returns nothing | error |
| [RQ0153](RQ0153.md) | A lambda or a method group passed to a call chosen at run time | error |
| [RQ0154](RQ0154.md) | Not callable | error |
| [RQ0155](RQ0155.md) | Type arguments cannot be inferred | error |
| [RQ0156](RQ0156.md) | No overload matches the delegate type | error |
| [RQ0157](RQ0157.md) | Not a variable after `out` or `ref` | error |
| [RQ0158](RQ0158.md) | A variable of the wrong type passed by reference | error |
| [RQ0159](RQ0159.md) | `out` or `ref` where it does not fit | error |
| [RQ0160](RQ0160.md) | An event used other than with `+=` or `-=` | error |
| [RQ0161](RQ0161.md) | A `do using` value that is not disposable | error |
| [RQ0162](RQ0162.md) | The variable of `do using` assigned in its block | error |
| [RQ0163](RQ0163.md) | No parameter of that name | error |
| [RQ0164](RQ0164.md) | A parameter given two arguments | error |
| [RQ0165](RQ0165.md) | A positional argument after a named one out of its position | error |
| [RQ0166](RQ0166.md) | A named argument where none can be named | error |
| [RQ0167](RQ0167.md) | A procedure's parameter left out | error |
| [RQ0168](RQ0168.md) | A value that cannot be awaited | error |
| [RQ0169](RQ0169.md) | A `catch` of a type that is not an exception | error |
| [RQ0170](RQ0170.md) | A `catch` that is never reached | error |
| [RQ0171](RQ0171.md) | `raise` of a value that is not an exception | error |
| [RQ0172](RQ0172.md) | `raise` alone outside a `catch` | error |
| [RQ0173](RQ0173.md) | Leaving a `finally` | error |
| [RQ0174](RQ0174.md) | Parse target that is not a string | error |
| [RQ0175](RQ0175.md) | Environment not registered | error |
| [RQ0176](RQ0176.md) | Command that is not a literal or interpolated string | error |
| [RQ0177](RQ0177.md) | A `use` names a type or namespace the host did not grant | error |
| [RQ0178](RQ0178.md) | `interpret` that the host does not allow | error |
| [RQ0179](RQ0179.md) | Assigning a variable `interpret` gives with `using` | error |
| [RQ0180](RQ0180.md) | A variable an `interpret` lists twice | error |
| [RQ0181](RQ0181.md) | `expose` of a variable that may not be assigned there | error |
| [RQ0182](RQ0182.md) | `default` after something that is not a dictionary type | error |
| [RQ0183](RQ0183.md) | A declaration with `default` that also gives a value | error |
| [RQ0184](RQ0184.md) | Wrong number of targets for a tuple | error |
| [RQ0185](RQ0185.md) | A value that cannot be deconstructed | error |
| [RQ0186](RQ0186.md) | A name that cannot name this tuple element | error |
| [RQ0187](RQ0187.md) | `.` outside the targets of a deconstruction | error |
| [RQ0188](RQ0188.md) | An array literal whose elements have no common type | error |
| [RQ0189](RQ0189.md) | An array literal with no element that has a type | error |
| [RQ0190](RQ0190.md) | Not a culture | error |
| [RQ0191](RQ0191.md) | Constant value not known when compiling | error |
| [RQ0192](RQ0192.md) | Constant assigned | error |
| [RQ0193](RQ0193.md) | Constant exposed | error |
| [RQ0194](RQ0194.md) | Declaration outside a deconstruction | error |
| [RQ0195](RQ0195.md) | Typed parse target that cannot read a word | error |
| [RQ0196](RQ0196.md) | Trace setting that is not one of Reqq's words | error |
| [RQ0197](RQ0197.md) | A clause a module cannot hold | error |
| [RQ0198](RQ0198.md) | Declared in two files of the program | error |
| [RQ0199](RQ0199.md) | `expose` on a module's procedure | error |
| [RQ0200](RQ0200.md) | `trace ?` in the code of an `interpret` whose run cannot pause | error |
| [RQ0201](RQ0201.md) | An async lambda or procedure as a delegate that returns no `Task` | error |
| [RQ0202](RQ0202.md) | A name the host exposed assigned without a setter, or as a variable | error |
| [RQ0203](RQ0203.md) | Read-only variable assigned | error |
| [RQ0204](RQ0204.md) | A value type or a string given to `is same as` | error |
| [RQ0205](RQ0205.md) | A blank before `[` after a value that can be indexed | warning |
| [RQ0206](RQ0206.md) | An element of a dictionary literal that is no entry | error |
| [RQ0207](RQ0207.md) | A number that is no rank in an array type | error |
| [RQ0208](RQ0208.md) | A name of the script that is also an expected enum member | error |
| [RQ0209](RQ0209.md) | An environment that takes no input | error |
| [RQ0210](RQ0210.md) | A command's input of the wrong type | error |
| [RQ0211](RQ0211.md) | A pattern that needs brackets | error |
| [RQ0212](RQ0212.md) | A comparison with nothing on its left | error |
| [RQ0213](RQ0213.md) | A value in a pattern that is no constant | error |
| [RQ0214](RQ0214.md) | A part of a pattern that changes nothing | warning |
| [RQ0215](RQ0215.md) | A pattern that is always true, or never | warning |
| [RQ0216](RQ0216.md) | A dot with no item | error |
| [RQ0217](RQ0217.md) | A lambda that ignores its item | error |
| [RQ0218](RQ0218.md) | A loop with a step of 0 | error |
| [RQ0219](RQ0219.md) | A `main` the script cannot start with | error |
| [RQ0220](RQ0220.md) | A `main` that is not run | warning |
| [RQ0221](RQ0221.md) | An object compared with a string | warning |
| [RQ0222](RQ0222.md) | `not` before a comparison | warning |
| [RQ0223](RQ0223.md) | `default` after joined text | warning |
| [RQ0224](RQ0224.md) | Comparison after joined text | info |
| [RQ0225](RQ0225.md) | A library's type that no `use` names | error |
| [RQ0226](RQ0226.md) | A type of a library that another needs | error |
| [RQ0227](RQ0227.md) | A script that can't be built into a program | error |
| [RQ0228](RQ0228.md) | A type that two libraries have | error |
| [RQ0229](RQ0229.md) | An `if` or a `select` whose values have no common type | error |
| [RQ0230](RQ0230.md) | A digit in single quotes becomes a number | warning |
| [RQ0666](RQ0666.md) | Jump considered harmful | warning |

| ID | Title | Severity |
|---|---|---|
| [RQ1000](RQ1000.md) | No `when` matched | error |
| [RQ1001](RQ1001.md) | Power not defined | error |
| [RQ1002](RQ1002.md) | Operator not defined for the run-time types | error |
| [RQ1003](RQ1003.md) | Calls nested too deeply | error |
| [RQ1004](RQ1004.md) | Member of a null value | error |
| [RQ1005](RQ1005.md) | No usable member of a dynamic value | error |
| [RQ1006](RQ1006.md) | No single overload for the run-time types | error |
| [RQ1007](RQ1007.md) | `raise` of null | error |
| [RQ1008](RQ1008.md) | `exit` in a lambda whose script has ended | error |
| [RQ1009](RQ1009.md) | The code given to `interpret` does not compile | error |
| [RQ1010](RQ1010.md) | The run was cancelled by its host | error |
| [RQ1011](RQ1011.md) | A dynamic value that cannot be deconstructed | error |
| [RQ1012](RQ1012.md) | Text that cannot be read as its type | error |
| [RQ1013](RQ1013.md) | `trace value` that names no setting | error |
| [RQ1014](RQ1014.md) | `parse pull` with no input | error |
| [RQ1015](RQ1015.md) | `trace ?` with no input | error |
| [RQ1016](RQ1016.md) | Too many unfinished async calls | error |
| [RQ1017](RQ1017.md) | An `await` that cannot wait without script threads | error |
| [RQ1018](RQ1018.md) | A value type or a string given to `is same as` at run time | error |
| [RQ1019](RQ1019.md) | A command's input of the wrong type at run time | error |
| [RQ1020](RQ1020.md) | A loop's step that is 0 at run time | error |

## The REPL and the `reqq` command

| ID | Title | Severity |
|---|---|---|
| [RQ9001](RQ9001.md) | A REPL meta-command written wrong | error |
| [RQ9002](RQ9002.md) | `#allow` or `--allow` cannot grant the type | error |
| [RQ9003](RQ9003.md) | The script cannot be read | error |
| [RQ9004](RQ9004.md) | A module found again replaces an entry's definition | warning |
| [RQ9005](RQ9005.md) | A `reqq` command-line option written wrong | error |
| [RQ9006](RQ9006.md) | A module an elevated run was not allowed | error |
| [RQ9007](RQ9007.md) | `.reqq` files cannot be registered | error |
| [RQ9008](RQ9008.md) | Footgun mode cannot be changed | error |
| [RQ9009](RQ9009.md) | A built program can't be written | error |
| [RQ9010](RQ9010.md) | A project that can't be built | error |
| [RQ9011](RQ9011.md) | A command the REPL is not allowed to run | error |
| [RQ9012](RQ9012.md) | The REPL can't go to a folder | error |

using BenchmarkDotNet.Running;

// Picks benchmarks from the command line, e.g. `--filter *Lexer*`; lists them when given none.
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);

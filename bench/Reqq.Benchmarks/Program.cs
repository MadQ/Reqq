using BenchmarkDotNet.Running;

// Picks benchmarks from the command line, e.g. `--filter *Lexer*`; lists them when given none.
// `--stack` runs the stack probe instead (#2).
if (args is ["--stack"])
	Reqq.Benchmarks.StackProbe.Run();
else
	BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);

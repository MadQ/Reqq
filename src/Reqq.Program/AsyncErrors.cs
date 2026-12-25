namespace Reqq.Programs;

/// <summary>The errors of <c>async</c> calls that nobody awaited and that do not end a run (.NET interop §3).</summary>
public static class AsyncErrors
{
	/// <summary>
	/// Runs <paramref name="run"/>, and then tells <paramref name="dropped"/> of the errors the run dropped, but for one that ended it
	/// after all: that of a call awaited through another task, <c>await Task.WhenAll(…)</c>, which the run throws.
	/// </summary>
	public static T Telling<T>(Action<Exception>? dropped, Func<Action<Exception>?, T> run)
	{
		if (dropped is null)
			return run(null);
		List<Exception> errors = [];
		Exception? own = null;
		try
		{
			return run(errors.Add);
		}
		catch (Exception error) when ((own = error) is null)
		{
			throw; // never: the filter only keeps the error
		}
		finally
		{
			// Each once: a call that awaits another through a WhenAll fails with the other's own exception.
			foreach (var error in errors.Distinct<Exception>(ReferenceEqualityComparer.Instance))
				if (!ReferenceEquals(error, own))
					dropped(error);
		}
	}
}

using System.Globalization;

namespace Woodpile.App.ViewModels;

public static class DiffSampleData
{
    public static IReadOnlyList<DiffSampleLine> Create(int lineCount)
    {
        var lines = new List<DiffSampleLine>(lineCount);
        var oldLine = 41;
        var newLine = 41;

        for (var i = 0; i < lineCount; i++)
        {
            var kind = (i % 13) switch
            {
                3 or 4 or 10 => DiffLineKind.Added,
                7 or 8 => DiffLineKind.Removed,
                _ => DiffLineKind.Context,
            };

            int? oldNumber = kind == DiffLineKind.Added ? null : oldLine++;
            int? newNumber = kind == DiffLineKind.Removed ? null : newLine++;

            var text = kind switch
            {
                DiffLineKind.Added => string.Create(
                    CultureInfo.InvariantCulture,
                    $"    var retry{i % 1000} = await ExecuteWithRetryAsync(work, attempt: {i});"),
                DiffLineKind.Removed => string.Create(
                    CultureInfo.InvariantCulture,
                    $"    return await work(); // removed path {i}"),
                _ => string.Create(
                    CultureInfo.InvariantCulture,
                    $"    var value{i % 1000} = ComputeResult(seed: {i}, state: current);"),
            };

            lines.Add(new DiffSampleLine(kind, oldNumber, newNumber, text));
        }

        return lines;
    }
}

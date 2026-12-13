using System.Text;

namespace Commute.Infrastructure.Gtfs;

/// <summary>
/// A forward-only reader for comma-separated files (RFC 4180): quoted fields may contain commas, line breaks and
/// doubled quotes. Spaces around unquoted values are dropped, as GTFS recommends.
/// </summary>
internal sealed class CsvReader(TextReader reader)
{
    private readonly List<string> _fields = [];
    private int _linesRead;

    /// <summary>The fields of the current record. Cleared by the next read.</summary>
    public IReadOnlyList<string> Fields => _fields;

    /// <summary>The line the current record starts on, counting from 1.</summary>
    public int LineNumber { get; private set; }

    /// <summary>Moves to the next record, skipping blank lines. Returns false at the end.</summary>
    /// <exception cref="FormatException">A quoted field is not closed, or is followed by other text.</exception>
    public async ValueTask<bool> ReadAsync(CancellationToken cancellationToken)
    {
        _fields.Clear();

        string? line;
        do
        {
            line = await ReadLineAsync(cancellationToken);
            if (line is null)
            {
                return false;
            }
        }
        while (string.IsNullOrWhiteSpace(line));

        LineNumber = _linesRead;
        var position = 0;
        while (true)
        {
            while (position < line.Length && line[position] == ' ')
            {
                position++;
            }

            if (position < line.Length && line[position] == '"')
            {
                (line, position) = await ReadQuotedAsync(line, position + 1, cancellationToken);
            }
            else
            {
                var comma = line.IndexOf(',', position);
                var end = comma < 0 ? line.Length : comma;
                _fields.Add(line.AsSpan(position, end - position).TrimEnd().ToString());
                position = end;
            }

            if (position == line.Length)
            {
                return true;
            }

            // Skip the comma. A comma at the end of the line starts one more, empty, field.
            position++;
        }
    }

    /// <param name="position">Just after the opening quote.</param>
    /// <returns>The line the field ends on, and the position of the comma or line end after it.</returns>
    private async ValueTask<(string Line, int Position)> ReadQuotedAsync(
        string line,
        int position,
        CancellationToken cancellationToken)
    {
        var value = new StringBuilder();
        while (true)
        {
            var quote = line.IndexOf('"', position);
            if (quote < 0)
            {
                value.Append(line, position, line.Length - position).Append('\n');
                line = await ReadLineAsync(cancellationToken)
                    ?? throw new FormatException($"line {LineNumber}: a quoted value is never closed");
                position = 0;
                continue;
            }

            value.Append(line, position, quote - position);
            position = quote + 1;
            if (position < line.Length && line[position] == '"')
            {
                value.Append('"');
                position++;
                continue;
            }

            while (position < line.Length && line[position] == ' ')
            {
                position++;
            }

            if (position < line.Length && line[position] != ',')
            {
                throw new FormatException($"line {LineNumber}: unexpected text after a quoted value");
            }

            _fields.Add(value.ToString());
            return (line, position);
        }
    }

    private async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        var line = await reader.ReadLineAsync(cancellationToken);
        if (line is not null)
        {
            _linesRead++;
        }

        return line;
    }
}

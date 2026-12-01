namespace BeverageService.Api.Domain;

public sealed class UnassignedTablesException : InvalidOperationException
{
    private UnassignedTablesException(IReadOnlyCollection<int> unassignedTableNumbers)
        : base(
            $"A waiter must be assigned to every table before the schedule can be locked. " +
            $"Unassigned table numbers: {string.Join(", ", unassignedTableNumbers)}.")
    {
        UnassignedTableNumbers = Array.AsReadOnly(unassignedTableNumbers.ToArray());
    }

    public IReadOnlyList<int> UnassignedTableNumbers { get; }

    internal static UnassignedTablesException Create(
        IReadOnlyCollection<int> unassignedTableNumbers)
    {
        ArgumentNullException.ThrowIfNull(unassignedTableNumbers);
        return new UnassignedTablesException(unassignedTableNumbers);
    }
}

namespace BeverageService.Domain;

public sealed class Table
{
    private Table(int number)
    {
        Id = Guid.NewGuid();
        PublicCode = Guid.NewGuid();
        Number = number;
    }

    public Guid Id { get; private set; }

    public Guid PublicCode { get; private set; }

    public int Number { get; private set; }

    public Guid? AssignedWaiterId { get; private set; }

    public static Table Create(int number)
    {
        if (number <= 0)
        {
            throw new ArgumentException("The table number must be positive.", nameof(number));
        }

        return new Table(number);
    }

    public void AssignTo(Guid waiterId)
    {
        if (waiterId == Guid.Empty)
        {
            throw new ArgumentException("A waiter ID is required.", nameof(waiterId));
        }

        if (AssignedWaiterId == waiterId)
        {
            throw new InvalidOperationException("The table is already assigned to this waiter.");
        }

        AssignedWaiterId = waiterId;
    }

    public bool IsAssignedTo(Guid waiterId)
    {
        return AssignedWaiterId == waiterId;
    }
}

namespace BeverageService.Api.Domain;

public static class TableSessionStateRules
{
    public static bool CanClose(
        TableSessionStatus status,
        bool hasPendingManagerIntervention)
    {
        return status == TableSessionStatus.Active
            && !hasPendingManagerIntervention;
    }
}

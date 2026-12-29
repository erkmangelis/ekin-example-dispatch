using Microsoft.AspNetCore.Http.HttpResults;

namespace Dispatch.Api.Features.Parcels;

/// <summary>
/// The problem answers of the dispatch endpoints. English here, with a matching entry in
/// Resources/Messages.resx and every translation (MessagesTests checks the keys).
/// </summary>
internal static class DispatchProblems
{
    public static ProblemHttpResult For(ParcelOutcome outcome) => outcome switch
    {
        ParcelOutcome.WrongStatus => Problem(StatusCodes.Status409Conflict, "Not possible now", "The parcel's status does not allow this step. Read it again to see where it is.", "parcel_wrong_status"),
        ParcelOutcome.Stale => Problem(StatusCodes.Status409Conflict, "Edit conflict", "The parcel changed since you read it. Read it again and retry.", "parcel_stale"),
        ParcelOutcome.UnknownDriver => Problem(StatusCodes.Status422UnprocessableEntity, "Unknown driver", "That driver is not one of this depot's active drivers.", "unknown_driver"),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Not a problem."),
    };

    /// <summary>Signed in, but nobody added this account's email as a <paramref name="role"/>.</summary>
    public static ProblemHttpResult NotMember(string role) =>
        Problem(StatusCodes.Status403Forbidden, "Not added yet", $"Your account is not a {role} here yet. Ask the company to add your email.", "not_member");

    public static ProblemHttpResult OffShift() =>
        Problem(StatusCodes.Status409Conflict, "Off shift", "Start your shift first.", "off_shift");

    private static ProblemHttpResult Problem(int status, string title, string detail, string code) =>
        TypedResults.Problem(statusCode: status, title: title, detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });
}

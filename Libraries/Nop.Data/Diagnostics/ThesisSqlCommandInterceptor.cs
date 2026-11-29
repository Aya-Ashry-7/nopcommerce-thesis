using System.Data.Common;
using LinqToDB.Interceptors;

namespace Nop.Data.Diagnostics;

/// <summary>
/// Observes SQL commands executed during an active thesis profiling scope.
/// </summary>
public sealed class ThesisSqlCommandInterceptor : CommandInterceptor
{
    public override DbCommand CommandInitialized(
        CommandEventData eventData,
        DbCommand command)
    {
        ThesisSqlCommandObserver.ObserveCommand(command.CommandText);

        return command;
    }
}

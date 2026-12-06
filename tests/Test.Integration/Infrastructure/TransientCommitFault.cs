using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using TaskFlow.Infrastructure.Data.Provider;

namespace Test.Integration.Infrastructure;

/// <summary>Where the injected failure lands relative to the database commit.</summary>
public enum CommitFault
{
    BeforeCommit,
    AfterCommit,
    PermanentBeforeCommit
}

/// <summary>Throws once at commit using a failure classified by the lane's execution strategy.</summary>
internal sealed class TransientCommitFault(CommitFault mode, Func<CancellationToken, Task>? onLanded = null)
    : DbTransactionInterceptor
{
    public int Faults { get; private set; }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (mode != CommitFault.AfterCommit) ThrowOnce();
        return ValueTask.FromResult(result);
    }

    public override async Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (mode != CommitFault.AfterCommit || Faults > 0) return;
        if (onLanded is not null) await onLanded(cancellationToken);
        ThrowOnce();
    }

    private void ThrowOnce()
    {
        if (Faults > 0) return;
        Faults++;
        if (mode == CommitFault.PermanentBeforeCommit)
            throw new InvalidOperationException("injected permanent commit failure");
        throw DbContainerFixture.Provider == TaskFlowDbProvider.PostgreSql
            ? new PostgresException("injected serialization failure", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure)
            : new TimeoutException("injected commit timeout");
    }
}

using System;
using System.Collections.Generic;

namespace Take.Blip.Builder.Hosting
{
    public interface IConfiguration
    {
        /// <summary>
        /// The input processing timeout during message processing
        /// </summary>
        TimeSpan InputProcessingTimeout { get; }

        int RedisDatabase { get; }

        string RedisKeyPrefix { get; }

        string InternalUris { get; }

        int MaxTransitionsByInput { get; }

        int TraceQueueBoundedCapacity { get; }

        int TraceQueueMaxDegreeOfParallelism { get; }

        TimeSpan TraceTimeout { get; }

        TimeSpan DefaultActionExecutionTimeout { get; }

        int ExecuteScriptLimitRecursion { get; }

        int ExecuteScriptMaxStatements { get; }

        long ExecuteScriptLimitMemory { get; }

        long ExecuteScriptLimitMemoryWarning { get; }

        TimeSpan ExecuteScriptTimeout { get; }

        TimeSpan ExecuteScriptV2Timeout { get; }

        int MaximumInputExpirationLoop { get; }

        long ExecuteScriptV2MaxRuntimeHeapSize { get; }

        long ExecuteScriptV2MaxRuntimeStackUsage { get; }

        /// <summary>
        /// Reuse V8 runtimes in ExecuteScriptV2 (<see cref="Actions.ExecuteScriptV2.V8RuntimePool"/>):
        /// a runtime serves up to ten scripts of the same bot and user, one at a time, each in a new
        /// context. Off by default.
        /// </summary>
        bool ExecuteScriptV2RuntimeReuse => false;

        Dictionary<string, string> ProcessCommandMetadatasToInsert { get; }
    }
}
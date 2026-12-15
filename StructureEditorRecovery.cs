#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace StructureHandler;

internal sealed partial class StructureEditorUI
{
    private static string RecoveryDirectory => Path.Combine(Plugin.StructuresDirectory, ".editor-recovery");
    private EditorRecovery? recovery;
    private Task? recoveryWrite;
    private StructureFile? recoverySnapshot;
    private string? availableDraft;
    private float nextCheckpoint;
    private void FindRecovery()
    {
        try
        {
            availableDraft = Directory.Exists(RecoveryDirectory) ?
                Directory.GetFiles(RecoveryDirectory, "*.draft").Where(p => p != recovery?.Path)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Could not list editor recovery files: " + ex.Message); }
    }

    private void RetireCheckpoint()
    {
        try { recovery?.Retire(); }
        catch (Exception ex) { Plugin.Log.LogWarning("Could not retire editor recovery copy: " + ex.Message); }
        recovery = null;
        recoverySnapshot = null;
        nextCheckpoint = 0;
    }

    private void Checkpoint()
    {
        if (recoveryWrite != null)
        {
            if (!recoveryWrite.IsCompleted) return;
            if (recoveryWrite.Exception != null)
            {
                status = "Recovery copy failed: " + recoveryWrite.Exception.GetBaseException().Message;
                recoverySnapshot = null;
            }
            recoveryWrite = null;
        }
        if (!dirty || historyDirty || brushStroke || history.Current == null ||
            ReferenceEquals(recoverySnapshot, history.Current) || Time.realtimeSinceStartup < nextCheckpoint) return;
        recovery ??= new EditorRecovery(Path.Combine(RecoveryDirectory, Guid.NewGuid().ToString("N") + ".draft"));
        recoverySnapshot = history.Current;
        nextCheckpoint = Time.realtimeSinceStartup + 5;
        recoveryWrite = recovery.WriteAsync(recoverySnapshot);
    }
}

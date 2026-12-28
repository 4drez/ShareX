// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ShareX.Platform.Windows.Native;

internal static class WindowsRecycleBin
{
    private const uint FOF_SILENT = 0x4, FOF_NOERRORUI = 0x400, FOF_WANTNUKEWARNING = 0x4000;
    private const uint FOFX_RECYCLEONDELETE = 0x80000, FOFX_EARLYFAILURE = 0x100000, FOFX_ADDUNDORECORD = 0x20000000;
    private const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;

    internal static bool MoveFile(string path)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA || !Path.IsPathFullyQualified(path) ||
            !File.Exists(path) || new DriveInfo(Path.GetPathRoot(path)!).DriveType != DriveType.Fixed ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return false;

        IFileOperation? operation = null;
        IntPtr item = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), out item);
            operation = (IFileOperation)new FileOperation();
            operation.SetOperationFlags(FOFX_RECYCLEONDELETE | FOFX_ADDUNDORECORD | FOF_SILENT |
                FOF_WANTNUKEWARNING | FOF_NOERRORUI | FOFX_EARLYFAILURE);
            RecycleOnlySink sink = new();
            operation.DeleteItem(item, sink);
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            return !aborted && sink.Recycled;
        }
        finally
        {
            if (operation != null) Marshal.ReleaseComObject(operation);
            if (item != IntPtr.Zero) Marshal.Release(item);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context,
        [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IntPtr item);

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation { }

    // Keep the native vtable order from shobjidl_core.h, including unused operations.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(IntPtr text);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr window);
        void ApplyPropertiesToItem(IntPtr item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item, IntPtr name, IntPtr sink);
        void RenameItems(IntPtr items, IntPtr name);
        void MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        void MoveItems(IntPtr items, IntPtr folder);
        void CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        void CopyItems(IntPtr items, IntPtr folder);
        void DeleteItem(IntPtr item, IFileOperationProgressSink sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        void StartOperations();
        void FinishOperations(int result);
        void PreRenameItem(uint flags, IntPtr item, IntPtr name);
        void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr renamed);
        void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr moved);
        void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr copied);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycled);
        void PreNewItem(uint flags, IntPtr folder, IntPtr name);
        void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created);
        void UpdateProgress(uint total, uint completed);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class RecycleOnlySink : IFileOperationProgressSink
    {
        public bool Recycled { get; private set; }

        // Shell may offer a permanent delete if the volume cannot recycle. Abort that operation.
        public int PreDeleteItem(uint flags, IntPtr item) =>
            (flags & TSF_DELETE_RECYCLE_IF_POSSIBLE) != 0 ? 0 : unchecked((int)0x80004004);

        public void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycled) =>
            Recycled = result >= 0 && recycled != IntPtr.Zero;

        public void StartOperations() { }
        public void FinishOperations(int result) { }
        public void PreRenameItem(uint flags, IntPtr item, IntPtr name) { }
        public void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr renamed) { }
        public void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
        public void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr moved) { }
        public void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
        public void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr copied) { }
        public void PreNewItem(uint flags, IntPtr folder, IntPtr name) { }
        public void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created) { }
        public void UpdateProgress(uint total, uint completed) { }
        public void ResetTimer() { }
        public void PauseTimer() { }
        public void ResumeTimer() { }
    }
}

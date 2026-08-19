// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{

    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using System.Diagnostics;
    using System.Globalization;
    using Microsoft.VisualStudio.Shell.Interop;
    using Microsoft.VisualStudio.Shell;
    using IServiceProvider = System.IServiceProvider;

    /// <summary>
    /// This object is in charge of reloading nodes that have file monikers that can be listened to changes
    /// </summary>
    internal class FileChangeManager : IVsFileChangeEvents
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        /// <summary>
        /// Defines a data structure that can link a item moniker to the item and its file change cookie.
        /// </summary>
        private struct ObservedItemInfo
        {
            /// <summary>
            /// Defines the id of the item that is to be reloaded.
            /// </summary>
            private uint itemID;

            /// <summary>
            /// Defines the file change cookie that is returned when listening on file changes on the nested project item.
            /// </summary>
            private uint fileChangeCookie;

            /// <summary>
            /// Defines the nested project item that is to be reloaded.
            /// </summary>
            public uint ItemID
            {
                get
                {
                    return this.itemID;
                }

                set
                {
                    this.itemID = value;
                }
            }

            /// <summary>
            /// Defines the file change cookie that is returned when listening on file changes on the nested project item.
            /// </summary>
            public uint FileChangeCookie
            {
                get
                {
                    return this.fileChangeCookie;
                }

                set
                {
                    this.fileChangeCookie = value;
                }
            }
        }

        /// <summary>
        /// Event that is raised when one of the observed file names have changed on disk.
        /// </summary>
        internal event EventHandler<FileChangedOnDiskEventArgs> FileChangedOnDisk;

        /// <summary>
        /// Reference to the FileChange service.
        /// </summary>
        private IVsFileChangeEx fileChangeService;

        /// <summary>
        /// Maps between the observed item identified by its filename (in canonicalized form) and the cookie used for subscribing 
        /// to the events.
        /// </summary>
        private Dictionary<string, ObservedItemInfo> observedItems = new Dictionary<string, ObservedItemInfo>();

        private bool disposed;

        public FileChangeManager(IServiceProvider serviceProvider)
        {
			Scope.LogDebug(">>> Entering FileChangeManager(serviceProvider={ServiceProvider})", serviceProvider);
            if (serviceProvider == null)
            {
				Scope.LogWarning("Throwing ArgumentNullException from FileChangeManager(serviceProvider={ServiceProvider})", serviceProvider);
                throw new ArgumentNullException("serviceProvider");
            }

            this.fileChangeService = (IVsFileChangeEx)serviceProvider.GetService(typeof(SVsFileChangeEx));
			Scope.LogDebug("FileChangeManager(serviceProvider={ServiceProvider}): fileChangeService → {FileChangeService}", serviceProvider, fileChangeService);

            if (this.fileChangeService == null)
            {
                // VS is in bad state, since the SVsFileChangeEx could not be proffered.
				Scope.LogWarning("Throwing InvalidOperationException from FileChangeManager(serviceProvider={ServiceProvider})", serviceProvider);
			Scope.LogDebug("<<< Exiting FileChangeManager(serviceProvider={ServiceProvider})", serviceProvider);
                throw new InvalidOperationException();
            }
        }

        public void Dispose()
        {
			Scope.LogDebug(">>> Entering Dispose()");
            // Don't dispose more than once
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
			Scope.LogDebug("Dispose(): this.disposed → {Arg0}", this.disposed);

            // Unsubscribe from the observed source files.
            foreach (ObservedItemInfo info in this.observedItems.Values)
            {
                this.fileChangeService.UnadviseFileChange(info.FileChangeCookie);
            }

            // Clean the observerItems list
            this.observedItems.Clear();
			Scope.LogDebug("<<< Exiting Dispose()");
        }

        /// <summary>
        /// Called when one of the file have changed on disk.
        /// </summary>
        /// <param name="numberOfFilesChanged">Number of files changed.</param>
        /// <param name="filesChanged">Array of file names.</param>
        /// <param name="flags">Array of flags indicating the type of changes. See _VSFILECHANGEFLAGS.</param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code.</returns>
        int IVsFileChangeEvents.FilesChanged(uint numberOfFilesChanged, string[] filesChanged, uint[] flags)
        {
            if (this.FileChangedOnDisk != null)
            {
                for (int i = 0; i < numberOfFilesChanged; i++)
                {
                    string fullFileName = Utilities.CanonicalizeFileName(filesChanged[i]);
                    if (this.observedItems.ContainsKey(fullFileName))
                    {
                        ObservedItemInfo info = this.observedItems[fullFileName];
                        this.FileChangedOnDisk(this, new FileChangedOnDiskEventArgs(fullFileName, info.ItemID, (_VSFILECHANGEFLAGS)flags[i]));
                    }
                }
            }

            return VSConstants.S_OK;
        }

        /// <summary>
        /// Notifies clients of changes made to a directory. 
        /// </summary>
        /// <param name="directory">Name of the directory that had a change.</param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code. </returns>
        int IVsFileChangeEvents.DirectoryChanged(string directory)
        {
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Observe when the given file is updated on disk. In this case we do not care about the item id that represents the file in the hierarchy.
        /// </summary>
        /// <param name="fileName">File to observe.</param>
        public void ObserveItem(string fileName)
        {
			Scope.LogDebug(">>> Entering ObserveItem(fileName={FileName})", fileName);
            this.ObserveItem(fileName, VSConstants.VSITEMID_NIL);
			Scope.LogDebug("<<< Exiting ObserveItem(fileName={FileName})", fileName);
        }
        
        /// <summary>
        /// Observe when the given file is updated on disk.
        /// </summary>
        /// <param name="fileName">File to observe.</param>
        /// <param name="id">The item id of the item to observe.</param>
        public void ObserveItem(string fileName, uint id)
        {
			Scope.LogDebug(">>> Entering ObserveItem(fileName={FileName},id={Id})", fileName, id);
            if (String.IsNullOrEmpty(fileName))
            {
				Scope.LogWarning("Throwing ArgumentException from ObserveItem(fileName={FileName},id={Id})", fileName, id);
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "fileName");
            }

            string fullFileName = Utilities.CanonicalizeFileName(fileName);
            if (!this.observedItems.ContainsKey(fullFileName))
            {
                // Observe changes to the file
                uint fileChangeCookie;
                ErrorHandler.ThrowOnFailure(this.fileChangeService.AdviseFileChange(fullFileName, (uint)(_VSFILECHANGEFLAGS.VSFILECHG_Time | _VSFILECHANGEFLAGS.VSFILECHG_Del), this, out fileChangeCookie));

                ObservedItemInfo itemInfo = new ObservedItemInfo();
				Scope.LogDebug("ObserveItem(fileName={FileName},id={Id}): itemInfo → {ItemInfo}", fileName, id, itemInfo);
				Scope.LogDebug("ObserveItem(fileName={FileName},id={Id}): itemInfo.ItemID → {Arg2}", fileName, id, itemInfo.ItemID);
				Scope.LogDebug("ObserveItem(fileName={FileName},id={Id}): itemInfo.FileChangeCookie → {Arg2}", fileName, id, itemInfo.FileChangeCookie);
                itemInfo.ItemID = id;
                itemInfo.FileChangeCookie = fileChangeCookie;

                // Remember that we're observing this file (used in FilesChanged event handler)
                this.observedItems.Add(fullFileName, itemInfo);
            }
			Scope.LogDebug("<<< Exiting ObserveItem(fileName={FileName},id={Id})", fileName, id);
        }

        /// <summary>
        /// Ignore item file changes for the specified item.
        /// </summary>
        /// <param name="fileName">File to ignore observing.</param>
        /// <param name="ignore">Flag indicating whether or not to ignore changes (1 to ignore, 0 to stop ignoring).</param>
        public void IgnoreItemChanges(string fileName, bool ignore)
        {
			Scope.LogDebug(">>> Entering IgnoreItemChanges(fileName={FileName},ignore={Ignore})", fileName, ignore);
            if (String.IsNullOrEmpty(fileName))
            {
				Scope.LogWarning("Throwing ArgumentException from IgnoreItemChanges(fileName={FileName},ignore={Ignore})", fileName, ignore);
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "fileName");
            }

            string fullFileName = Utilities.CanonicalizeFileName(fileName);
            if (this.observedItems.ContainsKey(fullFileName))
            {
                // Call ignore file with the flags specified.
                ErrorHandler.ThrowOnFailure(this.fileChangeService.IgnoreFile(0, fileName, ignore ? 1 : 0));
            }
			Scope.LogDebug("<<< Exiting IgnoreItemChanges(fileName={FileName},ignore={Ignore})", fileName, ignore);
        }

        /// <summary>
        /// Stop observing when the file is updated on disk.
        /// </summary>
        /// <param name="fileName">File to stop observing.</param>
        public void StopObservingItem(string fileName)
        {
			Scope.LogDebug(">>> Entering StopObservingItem(fileName={FileName})", fileName);
            if (String.IsNullOrEmpty(fileName))
            {
				Scope.LogWarning("Throwing ArgumentException from StopObservingItem(fileName={FileName})", fileName);
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "fileName");
            }

            string fullFileName = Utilities.CanonicalizeFileName(fileName);

            if (this.observedItems.ContainsKey(fullFileName))
            {
                // Get the cookie that was used for this.observedItems to this file.
                ObservedItemInfo itemInfo = this.observedItems[fullFileName];

                // Remove the file from our observed list. It's important that this is done before the call to 
                // UnadviseFileChange, because for some reason, the call to UnadviseFileChange can trigger a 
                // FilesChanged event, and we want to be able to filter that event away.
                this.observedItems.Remove(fullFileName);

                // Stop observing the file
                ErrorHandler.ThrowOnFailure(this.fileChangeService.UnadviseFileChange(itemInfo.FileChangeCookie));
            }
			Scope.LogDebug("<<< Exiting StopObservingItem(fileName={FileName})", fileName);
        }
    }
}

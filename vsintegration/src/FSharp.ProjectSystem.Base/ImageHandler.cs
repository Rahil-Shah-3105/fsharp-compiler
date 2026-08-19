// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class ImageHandler
    {
        private ImageList imageList;
        private List<IntPtr> iconHandles;

        /// <summary>
        /// Builds an empty ImageHandler object.
        /// </summary>
        public ImageHandler()
        {
			Scope.LogDebug(">>> Entering ImageHandler()");
            this.imageList = null;
            this.iconHandles = null;
			Scope.LogDebug("ImageHandler(): iconHandles → {IconHandles}", iconHandles);
			Scope.LogDebug("ImageHandler(resourceStream={ResourceStream}): imageList → {ImageList}", resourceStream, imageList);
			Scope.LogDebug("ImageHandler(): this.imageList → {Arg0}", this.imageList);
			Scope.LogDebug("<<< Exiting ImageHandler()");
        }

        /// <summary>
        /// Builds an ImageHandler object from a Stream providing the bitmap that
        /// stores the images for the image list.
        /// </summary>
        public ImageHandler(Stream resourceStream)
        {
			Scope.LogDebug(">>> Entering ImageHandler(resourceStream={ResourceStream})", resourceStream);
            if (null == resourceStream)
            {
				Scope.LogWarning("Throwing ArgumentNullException from ImageHandler(resourceStream={ResourceStream})", resourceStream);
                throw new ArgumentNullException("resourceStream");
            }
            imageList = Utilities.GetImageList(resourceStream);
			Scope.LogDebug("<<< Exiting ImageHandler(resourceStream={ResourceStream})", resourceStream);
        }

        /// <summary>
        /// Builds an ImageHandler object from an ImageList object.
        /// </summary>
        public ImageHandler(ImageList list)
        {
			Scope.LogDebug(">>> Entering ImageHandler(list={List})", list);
            if (null == list)
            {
				Scope.LogWarning("Throwing ArgumentNullException from ImageHandler(list={List})", list);
                throw new ArgumentNullException("list");
            }
            imageList = list;
			Scope.LogDebug("ImageHandler(list={List}): imageList → {ImageList}", list, imageList);
			Scope.LogDebug("<<< Exiting ImageHandler(list={List})", list);
        }

        /// <summary>
        /// Closes the ImageHandler object freeing its resources.
        /// </summary>
        public void Close()
        {
			Scope.LogDebug(">>> Entering Close()");
            if (null != iconHandles)
            {
                foreach (IntPtr hnd in iconHandles)
                {
                    if (hnd != IntPtr.Zero)
                    {
                        NativeMethods.DestroyIcon(hnd);
                    }
                }
                iconHandles = null;
				Scope.LogDebug("Close(): iconHandles → {IconHandles}", iconHandles);
            }

            if (null != imageList)
            {
                imageList.Dispose();
                imageList = null;
				Scope.LogDebug("Close(): imageList → {ImageList}", imageList);
            }
			Scope.LogDebug("<<< Exiting Close()");
        }

        public void AddImage(Image image)
        {
			Scope.LogDebug(">>> Entering AddImage(image={Image})", image);
            if (null == image)
            {
				Scope.LogWarning("Throwing ArgumentNullException from AddImage(image={Image})", image);
                throw new ArgumentNullException("image");
            }
            if (null == imageList)
            {
                imageList = new ImageList();
            }
			Scope.LogDebug("AddImage(image={Image}): imageList → {ImageList}", image, imageList);
            imageList.Images.Add(image);
            if (null != iconHandles)
            {
                iconHandles.Add(IntPtr.Zero);
            }
			Scope.LogDebug("<<< Exiting AddImage(image={Image})", image);
        }

        /// <summary>
        /// Get or set the ImageList object for this ImageHandler.
        /// </summary>
        public ImageList ImageList
        {
            get { return imageList; }
            set 
            {
                Close();
                imageList = value;
            }
        }

        /// <summary>
        /// Returns the handle to an icon build from the image of index
        /// iconIndex in the image list.
        /// </summary>
        public IntPtr GetIconHandle(int iconIndex)
        {
			Scope.LogDebug(">>> Entering GetIconHandle(iconIndex={IconIndex})", iconIndex);
            // Verify that the object is in a consistent state.
            if ((null == imageList))
            {
				Scope.LogWarning("Throwing InvalidOperationException from GetIconHandle(iconIndex={IconIndex})", iconIndex);
                throw new InvalidOperationException();
            }
            // Make sure that the list of handles is initialized.
            if (null == iconHandles)
            {
                InitHandlesList();
            }

            // Verify that the index is inside the expected range.
            if ((iconIndex < 0) || (iconIndex >= iconHandles.Count))
            {
				Scope.LogWarning("Throwing ArgumentOutOfRangeException from GetIconHandle(iconIndex={IconIndex})", iconIndex);
                throw new ArgumentOutOfRangeException("iconIndex");
            }

            // Check if the icon is in the cache.
            if (IntPtr.Zero == iconHandles[iconIndex])
            {
                Bitmap bitmap = imageList.Images[iconIndex] as Bitmap;
                // If the image is not a bitmap, then we cannot build the icon,
                // so we have to return a null handle.
                if (null == bitmap)
                {
                    return IntPtr.Zero;
                }

                iconHandles[iconIndex] = bitmap.GetHicon();
            }

			Scope.LogDebug("<<< Exiting GetIconHandle(iconIndex={IconIndex})", iconIndex);
            return iconHandles[iconIndex];
        }

        private void InitHandlesList()
        {
			Scope.LogDebug(">>> Entering InitHandlesList()");
            iconHandles = new List<IntPtr>(imageList.Images.Count);
            for (int i = 0; i < imageList.Images.Count; ++i)
            {
                iconHandles.Add(IntPtr.Zero);
            }
			Scope.LogDebug("<<< Exiting InitHandlesList()");
        }
    }
}

using Foundation;
using Miko.Native;
using Miko.Native.FilePicker;
using UIKit;
using UniformTypeIdentifiers;

namespace Miko.iOS.Native;

internal sealed class IosFilePickerService(INativeHostContext context) : FilePickerServiceBase
{
    protected override async Task<IReadOnlyList<PickedFile>> SelectAsync(bool multiple, string[] extensions)
    {
        var presenter = context.RequireHost<IosNativeHost>().TopViewController;
        var types = extensions.Select(x => UTType.CreateFromExtension(x[1..], UTTypes.Data)).OfType<UTType>().ToArray();
        // Import a sandbox copy, so reading does not depend on a security-scoped URL.
        using var picker = new UIDocumentPickerViewController(
            types.Length == 0 ? [UTTypes.Data] : types, true) { AllowsMultipleSelection = multiple };
        using var callback = new PickerDelegate();
        picker.Delegate = callback;
        picker.ModalInPresentation = true;
        presenter.PresentViewController(picker, true, null);
        return await callback.Completion.Task;
    }

    private sealed class PickerDelegate : UIDocumentPickerDelegate
    {
        internal readonly TaskCompletionSource<IReadOnlyList<PickedFile>> Completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void WasCancelled(UIDocumentPickerViewController controller) => Completion.TrySetCanceled();

        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            try { Completion.TrySetResult(urls.Select(url => PickedFile.FromPath(url.Path!)).ToArray()); }
            catch (Exception error) { Completion.TrySetException(error); }
        }
    }
}

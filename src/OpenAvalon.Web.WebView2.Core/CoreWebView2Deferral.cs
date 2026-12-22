using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core
{
    /// <summary>Puts the answer to an event off until <see cref="Complete"/>, for a handler that has to wait for something.</summary>
    public sealed class CoreWebView2Deferral : IDisposable
    {
        private WebViewDeferrableEventArgs? _args;

        internal CoreWebView2Deferral(WebViewDeferrableEventArgs args) => _args = args;

        /// <summary>The handler is done. Call it on the thread of the web view; more calls do nothing.</summary>
        public void Complete()
        {
            WebViewDeferrableEventArgs? args = _args;
            _args = null;
            args?.CompleteOne();
        }

        /// <inheritdoc cref="Complete"/>
        public void Dispose() => Complete();
    }
}

namespace OpenAvalon.Web.WebView2.Core.Backends
{
    /// <summary>Data of an event whose handlers may answer later.</summary>
    public abstract class WebViewDeferrableEventArgs : EventArgs
    {
        private int _open;
        private bool _raised;
        private Action? _completed;

        /// <summary>
        /// Takes the time until <see cref="Microsoft.Web.WebView2.Core.CoreWebView2Deferral.Complete"/> to answer. The page waits.
        /// </summary>
        /// <exception cref="InvalidOperationException">The handlers have returned already.</exception>
        public Microsoft.Web.WebView2.Core.CoreWebView2Deferral GetDeferral()
        {
            if (_raised)
            {
                throw new InvalidOperationException("A deferral is taken before the handler returns.");
            }

            _open++;
            return new Microsoft.Web.WebView2.Core.CoreWebView2Deferral(this);
        }

        /// <summary>For backends, after the event was raised: whether a handler answers later.</summary>
        public bool IsDeferred => _open != 0;

        /// <summary>For backends, after the event was raised: calls back when every handler has answered, now or later.</summary>
        public void WhenCompleted(Action completed)
        {
            _raised = true;
            if (_open == 0)
            {
                completed();
            }
            else
            {
                _completed = completed;
            }
        }

        internal void CompleteOne()
        {
            if (--_open == 0 && _completed is { } completed)
            {
                _completed = null;
                completed();
            }
        }
    }
}

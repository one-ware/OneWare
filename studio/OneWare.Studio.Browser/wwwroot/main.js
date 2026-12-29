const is_browser = typeof window != "undefined";
if (!is_browser) throw new Error(`Expected to be running in a browser`);

// The app uses threads, which browsers only allow with these headers
if (!globalThis.crossOriginIsolated) {
    document.querySelector("#avalonia-splash .loader")?.remove();
    const message = document.querySelector("#avalonia-splash .warningText");
    if (message) message.textContent = "OneWare Studio can't start here. It needs a secure connection (https) and a "
        + "server that sends the Cross-Origin-Opener-Policy and Cross-Origin-Embedder-Policy headers.";
    throw new Error("The page is not cross-origin isolated");
}

// Not a static import, that would already fail without the headers
const {dotnet} = await import('./_framework/dotnet.js');

const dotnetRuntime = await dotnet
    .withDiagnosticTracing(false)
    .withApplicationArgumentsFromQuery()
    // A thread can only start on a web worker that is already loaded. With too few of them the start-up blocks forever.
    .withConfig({pthreadPoolInitialSize: 24, pthreadPoolUnusedSize: 4})
    .create();

const config = dotnetRuntime.getConfig();

await dotnetRuntime.runMain(config.mainAssemblyName, [globalThis.location.href]);
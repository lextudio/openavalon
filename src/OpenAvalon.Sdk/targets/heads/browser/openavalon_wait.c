#include <emscripten.h>
// Window.ShowDialog in a page: returns at the next animation frame. Every call through a suspending import suspends, so
// this is an import of its own and not one of the runtime's. openavalon-dialogs.js replaces the body.
EM_JS(void, openavalon_wait_for_frame_js, (void), { throw new Error("openavalon-dialogs.js was not loaded before the runtime"); });
EMSCRIPTEN_KEEPALIVE void openavalon_wait_for_frame(void) { openavalon_wait_for_frame_js(); }

package org.librewpf;

import android.os.Handler;
import android.os.Looper;

import java.util.ArrayList;

/**
 * Runs the messages of the main thread until exit() is called, for a WPF dialog that blocks its caller. Looper.loop() can run inside a message,
 * but it has no method that ends it: an exception does, thrown from a message of its own, so that no other code is on the stack.
 */
public final class ModalLoop {
    private static final class Exit extends RuntimeException {
        final ModalLoop loop;

        Exit(ModalLoop loop) {
            super(null, null, false, false);
            this.loop = loop;
        }
    }

    public void run() {
        ArrayList<ModalLoop> outer = new ArrayList<>();
        while (true) {
            try {
                Looper.loop();
                break; // the looper itself has quit
            } catch (Exit exit) {
                if (exit.loop == this) {
                    break;
                }
                // For a loop around this one, which started after that message was posted: it has to wait for this one.
                outer.add(exit.loop);
            }
        }
        for (ModalLoop loop : outer) {
            loop.exit();
        }
    }

    public void exit() {
        new Handler(Looper.myLooper()).post(() -> {
            throw new Exit(this);
        });
    }
}

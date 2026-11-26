#!/bin/sh
# Starts the pinned Chrome for Testing inside the container (CSSIMG_CHROME points here).
#
# --no-sandbox: App Service containers cannot give Chrome its own sandbox (no user namespaces, no setuid helper),
#   and Chrome refuses to start without one unless told. The container is the isolation boundary: this Chrome only
#   renders pages uxc generated itself, served from 127.0.0.1 under a Content-Security-Policy of 'self'.
# --disable-dev-shm-usage: container /dev/shm is small (64 MB); large pages would crash the renderer.
# Neither flag changes how a page is rasterized.
exec /opt/uxc/tools/chrome/chrome-linux64/chrome --no-sandbox --disable-dev-shm-usage "$@"

# The SoMockup web portal with the uxc converter, for Azure App Service (Linux, custom container).
#
# Built by deploy.ps1 with "az acr build" from a staged copy of the repository (only what the build needs), so no
# local Docker is required. Layout inside the image:
#
#   /opt/uxc/bin/uxc                         the uxc CLI (self-contained), run by the portal as a child process
#   /opt/uxc/rules, /opt/uxc/vendor          built-in rules and vendored assets (found by walking up from bin/)
#   /opt/uxc/tools/chrome/chrome-linux64     the pinned Chrome for Testing (sha256-checked)
#   /opt/uxc/tools/tessdata/eng.traineddata  the pinned OCR data (sha256-checked)
#   /opt/somockup                            the portal (self-contained), listening on 8080
#
# The image runs Ubuntu 26.04: the distribution the repository's Linux CI runs on, and the one the OCR packages in
# tools/tessdata-version.json (linuxPackages) are pinned for.
#
# The build stage runs Ubuntu 24.04. Its output is only files (self-contained publishes, Chrome, OCR data), and the
# Docker engine of ACR Tasks rejects a system call that the tar of 26.04 needs ("Cannot open: Function not
# implemented" while installing the SDK).

ARG UBUNTU=ubuntu:26.04
ARG BUILD_UBUNTU=ubuntu:24.04

# ---- Build ---------------------------------------------------------------------------------------------------------
FROM ${BUILD_UBUNTU} AS build
ENV DEBIAN_FRONTEND=noninteractive \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    CI=true
RUN apt-get update \
 && apt-get install -y --no-install-recommends ca-certificates curl unzip jq libssl3t64 libstdc++6 zlib1g \
 && rm -rf /var/lib/apt/lists/*

# The SDK pinned in global.json (10.0.3xx feature band), installed exactly as global.json asks.
WORKDIR /src
COPY global.json ./
RUN curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
 && bash /tmp/dotnet-install.sh --jsonfile /src/global.json --install-dir /usr/share/dotnet \
 && ln -s /usr/share/dotnet/dotnet /usr/local/bin/dotnet \
 && dotnet --version

COPY . .

# The staged context has no git metadata: deploy.ps1 passes the external/cssimg commit that uxc records.
ARG CSSIMG_COMMIT

# Self-contained, so the runtime image needs no .NET installation. The ImageSharp advisories (NU1902/NU1903) would
# otherwise fail a fresh restore, because warnings are errors in this repository (see the README).
RUN test -n "$CSSIMG_COMMIT" \
 && dotnet publish src/Uxc.Cli/Uxc.Cli.csproj -c Release -r linux-x64 --self-contained true \
        -p:WarningsNotAsErrors=NU1902%3BNU1903 -p:CssimgCommit=$CSSIMG_COMMIT -o /out/uxc/bin \
 && dotnet publish web/Uxc.Web/Uxc.Web.csproj -c Release -r linux-x64 --self-contained true \
        -p:WarningsNotAsErrors=NU1902%3BNU1903 -o /out/web \
 && cp -r rules vendor /out/uxc/

# The pinned browser and OCR data, verified against the hashes recorded in the repository.
RUN set -eu; \
    chrome=external/cssimg/tools/chrome-version.json; \
    url="$(jq -r .baseUrl $chrome)/$(jq -r .version $chrome)/linux64/$(jq -r .platforms.linux64.archive $chrome)"; \
    sha="$(jq -r .platforms.linux64.sha256 $chrome)"; \
    test -n "$sha"; \
    curl -fsSL "$url" -o /tmp/chrome.zip; \
    echo "$sha  /tmp/chrome.zip" | sha256sum -c -; \
    mkdir -p /out/uxc/tools/chrome; \
    unzip -q /tmp/chrome.zip -d /out/uxc/tools/chrome; \
    ocr=tools/tessdata-version.json; \
    mkdir -p /out/uxc/tools/tessdata; \
    for name in $(jq -r '.files[].name' $ocr); do \
        curl -fsSL "$(jq -r .baseUrl $ocr)/$(jq -r .version $ocr)/$name" -o "/out/uxc/tools/tessdata/$name"; \
        echo "$(jq -r --arg n "$name" '.files[] | select(.name == $n) | .sha256' $ocr)  /out/uxc/tools/tessdata/$name" | sha256sum -c -; \
    done; \
    jq -r '.linuxPackages[]' $ocr > /out/ocr-packages.txt; \
    test -s /out/ocr-packages.txt

COPY azure-deploy/chrome-no-sandbox.sh /out/uxc/chrome-no-sandbox
RUN sed -i 's/\r$//' /out/uxc/chrome-no-sandbox && chmod 755 /out/uxc/chrome-no-sandbox

# ---- Runtime -------------------------------------------------------------------------------------------------------
FROM ${UBUNTU} AS runtime
ENV DEBIAN_FRONTEND=noninteractive
COPY --from=build /out/ocr-packages.txt /tmp/ocr-packages.txt

# .NET (self-contained) needs OpenSSL, zlib and libstdc++; Chrome needs the X/GTK-less headless set below and fonts;
# OCR needs the pinned Tesseract and Leptonica packages.
RUN apt-get update \
 && apt-get install -y --no-install-recommends \
        ca-certificates libssl3t64 libstdc++6 zlib1g \
        fontconfig fonts-liberation fonts-dejavu-core \
        libasound2t64 libatk-bridge2.0-0t64 libatk1.0-0t64 libatspi2.0-0t64 libcairo2 libcups2t64 libdbus-1-3 \
        libdrm2 libexpat1 libgbm1 libglib2.0-0t64 libnspr4 libnss3 libpango-1.0-0 libx11-6 libxcb1 \
        libxcomposite1 libxdamage1 libxext6 libxfixes3 libxkbcommon0 libxrandr2 \
        $(cat /tmp/ocr-packages.txt) \
 && rm -rf /var/lib/apt/lists/* /tmp/ocr-packages.txt

COPY --from=build /out/uxc /opt/uxc
COPY --from=build /out/web /opt/somockup

# Fail the build, naming the library, if Chrome would not start for want of one.
RUN missing="$(ldd /opt/uxc/tools/chrome/chrome-linux64/chrome | grep 'not found' || true)"; \
    if [ -n "$missing" ]; then echo "Chrome is missing libraries:"; echo "$missing"; exit 1; fi

ENV CSSIMG_CHROME=/opt/uxc/chrome-no-sandbox \
    OMP_THREAD_LIMIT=1 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    Conversion__Executable=/opt/uxc/bin/uxc \
    ASPNETCORE_HTTP_PORTS=8080

# Self-test: convert a golden mock-up exactly as the portal does, to prove the image's converter works (browser,
# fonts, OCR). A broken image scores far below SELFTEST_MIN and is never pushed. SELFTEST_MIN is deliberately not the
# portal's selling bar (Conversion:FidelityThreshold, 95% to 99.9%): Linux renders text slightly differently from Windows (login-basic measured 98.84% here
# against 100% on Windows), and the portal applies its own bar to every conversion before charging anything.
# --build-arg SELFTEST=0 skips the test.
ARG SELFTEST=1
ARG SELFTEST_MIN=0.95
COPY tests/golden/synthetic/login-basic/mockup.png /tmp/selftest/mockup.png
RUN if [ "$SELFTEST" = "1" ]; then \
        /opt/uxc/bin/uxc generate /tmp/selftest/mockup.png --out /tmp/selftest/out --threshold $SELFTEST_MIN --json > /tmp/selftest/result.json; \
        code=$?; cat /tmp/selftest/result.json; \
        if [ $code -ne 0 ]; then echo "uxc self-test failed (exit $code): login-basic did not reach $SELFTEST_MIN similarity on this image"; exit 1; fi; \
    fi; \
    rm -rf /tmp/selftest /tmp/uxc-*

EXPOSE 8080
WORKDIR /opt/somockup
ENTRYPOINT ["/opt/somockup/Uxc.Web"]

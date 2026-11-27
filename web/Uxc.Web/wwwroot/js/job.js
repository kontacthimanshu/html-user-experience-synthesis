// Step 3 (result): shows conversion progress and reloads when the verdict is in.
// Step 4 (payment): opens Razorpay Checkout and confirms the payment with the server.
(function () {
    "use strict";
    var root = document.getElementById("job");
    if (!root) { return; }
    var url = root.dataset.jobUrl;

    // ---- Progress. uxc does not report its own progress, so the conversion part of the bar is an estimate from the
    // image size and the time since the converter started. It eases towards 95% and only completes with the result.
    var bar = document.getElementById("convert-bar");
    if (root.dataset.poll === "true") {
        var state = root.dataset.state;
        var estimate = Math.max(10, parseInt(root.dataset.estimated, 10) || 30);
        var elapsed = 0;
        var lastPoll = Date.now();

        var show = function (value) {
            if (!bar) { return; }
            var v = Math.max(0, Math.min(100, Math.round(value)));
            bar.style.width = v + "%";
            bar.textContent = v + "%";
            bar.parentElement.setAttribute("aria-valuenow", String(v));
        };
        var converting = function (seconds) {
            // 5% for the upload, then up to 95% following 1 - e^(-t/T): about 70% at the estimate, never 100% by itself.
            return 5 + 90 * (1 - Math.exp(-1.2 * seconds / estimate));
        };
        var render = function () {
            if (state === "Queued") { show(5); return; }
            if (state === "Converting") {
                var t = elapsed + (Date.now() - lastPoll) / 1000;
                show(converting(t));
                var eta = document.getElementById("convert-eta");
                if (eta) {
                    var left = Math.round(estimate - t);
                    eta.textContent = left > 0 ? "Estimated time left: about " + left + " s" : "Almost there, finishing the final checks…";
                }
            }
        };
        var setStage = function (s) {
            var title = document.getElementById("progress-title");
            var stage = document.getElementById("convert-stage");
            var queued = document.getElementById("stage-queued");
            var conv = document.getElementById("stage-converting");
            if (s === "Converting") {
                if (title) { title.textContent = "Converting and measuring your mock-up…"; }
                if (stage) { stage.textContent = "Generating HTML, rendering in Chrome, comparing, correcting"; }
                if (queued) { queued.className = "done"; }
                if (conv) { conv.className = "current"; }
            }
        };

        var poll = function () {
            fetch(url + "/status", { headers: { "Accept": "application/json" }, cache: "no-store" })
                .then(function (r) { return r.ok ? r.json() : null; })
                .then(function (s) {
                    if (s) {
                        var finished = s.state !== "Queued" && s.state !== "Converting";
                        if (finished && s.state !== state) {
                            show(100);
                            setTimeout(function () { window.location.reload(); }, 400);
                            return;
                        }
                        if (s.state !== state && s.state === "Paid") { window.location.reload(); return; }
                        if (s.state === "Converting" && state === "Queued") { setStage("Converting"); }
                        state = s.state;
                        estimate = Math.max(10, s.estimatedSeconds || estimate);
                        elapsed = s.elapsedSeconds || 0;
                        lastPoll = Date.now();
                        var detail = document.getElementById("progress-detail");
                        if (detail && state === "Queued") {
                            detail.textContent = s.queueAhead > 0 ? s.queueAhead + " conversion(s) ahead of yours." : "Starting shortly…";
                        }
                    }
                    setTimeout(poll, 2000);
                })
                .catch(function () { setTimeout(poll, 5000); });
        };

        render();
        setInterval(render, 250);
        setTimeout(poll, 1000);
    }

    // ---- Payment.
    var pay = document.getElementById("pay");
    var error = document.getElementById("pay-error");
    if (!pay) { return; }
    var token = root.dataset.token;

    function fail(message) {
        error.textContent = message;
        error.classList.remove("d-none");
        pay.disabled = false;
        pay.textContent = pay.dataset.label;
    }

    function post(path, fields) {
        return fetch(url + path, {
            method: "POST",
            headers: { "RequestVerificationToken": token, "Content-Type": "application/x-www-form-urlencoded" },
            body: new URLSearchParams(fields || {})
        }).then(function (r) {
            return r.json().catch(function () { return {}; }).then(function (j) { return { ok: r.ok, body: j }; });
        });
    }

    pay.dataset.label = pay.textContent;
    var acceptBelow = document.getElementById("accept-below");   // only below the guarantee: buying the page as it is
    pay.addEventListener("click", function () {
        if (acceptBelow && !acceptBelow.checked) { fail("Please tick the box to confirm that you are buying this page as it is."); acceptBelow.focus(); return; }
        if (typeof Razorpay === "undefined") { fail("The payment window could not be loaded. Check your connection or ad blocker, then reload the page."); return; }
        pay.disabled = true;
        pay.textContent = "Opening secure payment…";
        error.classList.add("d-none");
        post("/order", { acceptBelowGuarantee: acceptBelow && acceptBelow.checked ? "true" : "false" }).then(function (res) {
            if (!res.ok) { fail(res.body.error || "The payment could not be started."); return; }
            var order = res.body;
            var checkout = new Razorpay({
                key: order.keyId,
                order_id: order.orderId,
                amount: order.amount,
                currency: order.currency,
                name: root.dataset.brand,
                description: acceptBelow ? "Mock-up to HTML conversion, as it is (below the guarantee)" : "Mock-up to HTML conversion (" + (root.dataset.bar || "95%") + " fidelity guaranteed)",
                prefill: { name: root.dataset.name, email: root.dataset.email },
                theme: { color: root.dataset.theme },
                handler: function (response) {
                    pay.textContent = "Confirming your payment…";
                    post("/payment", response).then(function (r) {
                        if (r.ok) { window.location.assign(url); }
                        else { fail(r.body.error || "The payment could not be verified."); }
                    }).catch(function () { fail("We could not confirm the payment. If you were charged it is confirmed automatically; open your result page again in a minute."); });
                },
                modal: { ondismiss: function () { pay.disabled = false; pay.textContent = pay.dataset.label; } }
            });
            checkout.on("payment.failed", function (r) {
                fail((r && r.error && r.error.description) || "The payment failed. You have not been charged.");
            });
            checkout.open();
        }).catch(function () { fail("The payment could not be started. Please try again."); });
    });
})();

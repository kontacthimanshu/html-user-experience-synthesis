// Step 2 (upload): checks the chosen file, then posts it with a progress bar and moves on to the conversion page.
// Without script the form still posts normally; the server checks everything again either way.
(function () {
    "use strict";
    var form = document.getElementById("upload-form");
    if (!form) { return; }
    var input = document.getElementById("Mockup");
    var terms = document.getElementById("AcceptTerms");
    var fileError = document.getElementById("mockup-error");
    var termsError = document.getElementById("terms-error");
    var formError = document.getElementById("form-error");
    var submit = document.getElementById("upload-submit");
    var progress = document.getElementById("upload-progress");
    var bar = document.getElementById("upload-bar");
    var percent = document.getElementById("upload-percent");
    var label = document.getElementById("upload-label");
    var max = parseInt(input.dataset.maxBytes, 10);

    function checkFile() {
        var files = input.files;
        var message = "";
        if (!files || files.length === 0) { message = "Choose a PNG or JPEG mock-up to convert."; }
        else if (files.length > 1) { message = "Upload one mock-up at a time."; }
        else if (!/\.(png|jpe?g)$/i.test(files[0].name)) { message = "Only PNG and JPEG (.png, .jpg, .jpeg) files are accepted."; }
        else if (files[0].size > max) { message = "The file is larger than " + Math.floor(max / 1048576) + " MB."; }
        fileError.textContent = message;
        input.classList.toggle("is-invalid", message !== "");
        return message === "";
    }

    function checkTerms() {
        var ok = terms.checked;
        termsError.textContent = ok ? "" : "Please accept the terms to continue.";
        return ok;
    }

    function setProgress(value, text) {
        var v = Math.max(0, Math.min(100, Math.round(value)));
        bar.style.width = v + "%";
        bar.parentElement.setAttribute("aria-valuenow", String(v));
        percent.textContent = v + "%";
        if (text) { label.textContent = text; }
    }

    function reset(message) {
        progress.classList.add("d-none");
        submit.disabled = false;
        submit.textContent = "Convert";
        if (message) { formError.textContent = message; formError.classList.remove("d-none"); }
    }

    input.addEventListener("change", checkFile);
    terms.addEventListener("change", checkTerms);
    form.addEventListener("submit", function (e) {
        var ok = checkFile() & checkTerms();
        if (!ok) { e.preventDefault(); return; }
        if (!window.XMLHttpRequest || !window.FormData) { submit.disabled = true; return; }   // plain post

        e.preventDefault();
        formError.classList.add("d-none");
        submit.disabled = true;
        submit.textContent = "Converting…";
        progress.classList.remove("d-none");
        setProgress(0, "Uploading your mock-up…");

        var xhr = new XMLHttpRequest();
        xhr.open("POST", form.action);
        xhr.setRequestHeader("Accept", "application/json");
        xhr.upload.addEventListener("progress", function (ev) {
            if (ev.lengthComputable) { setProgress(ev.loaded / ev.total * 100, "Uploading your mock-up…"); }
        });
        xhr.upload.addEventListener("load", function () { setProgress(100, "Uploaded. Starting the conversion…"); });
        xhr.addEventListener("load", function () {
            var body = {};
            try { body = JSON.parse(xhr.responseText); } catch (err) { body = {}; }
            if (body.redirect) { window.location.assign(body.redirect); return; }
            if (xhr.status === 429) { reset("Too many uploads from your connection. Please wait a little and try again."); return; }
            var errors = body.errors || {};
            fileError.textContent = (errors.Mockup || []).join(" ");
            input.classList.toggle("is-invalid", !!errors.Mockup);
            termsError.textContent = (errors.AcceptTerms || []).join(" ");
            reset((errors.form || []).join(" ") || (errors.Mockup || errors.AcceptTerms ? "" : "The upload failed. Please try again."));
        });
        xhr.addEventListener("error", function () { reset("The upload failed. Check your connection and try again."); });
        xhr.send(new FormData(form));
    });
})();

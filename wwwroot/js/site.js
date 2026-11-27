// CinemaFind - small UI helpers (no framework needed)
(function () {
    "use strict";

    // 1) Navbar gets a border once the page is scrolled.
    var nav = document.getElementById("cfNavbar");
    if (nav) {
        var onScroll = function () {
            nav.classList.toggle("scrolled", window.scrollY > 10);
        };
        onScroll();
        window.addEventListener("scroll", onScroll, { passive: true });
    }

    // 2) Range sliders show their current value:  <input type="range" data-output="#id">
    document.querySelectorAll('input[type="range"][data-output]').forEach(function (range) {
        var output = document.querySelector(range.getAttribute("data-output"));
        if (!output) { return; }
        var update = function () { output.textContent = range.value + "%"; };
        range.addEventListener("input", update);
        update();
    });

    // 3) Star rating hint:  <div class="star-rating" data-hint="#id">
    document.querySelectorAll(".star-rating[data-hint]").forEach(function (widget) {
        var hint = document.querySelector(widget.getAttribute("data-hint"));
        if (!hint) { return; }
        var labels = ["Awful", "Bad", "Poor", "Weak", "Okay", "Decent", "Good", "Great", "Excellent", "Masterpiece"];
        widget.querySelectorAll("input").forEach(function (input) {
            input.addEventListener("change", function () {
                hint.textContent = input.value + "/10 - " + labels[parseInt(input.value, 10) - 1];
            });
        });
        var checked = widget.querySelector("input:checked");
        if (checked) { hint.textContent = checked.value + "/10 - " + labels[parseInt(checked.value, 10) - 1]; }
    });

    // 4) Auto-submit filter forms when a select with data-autosubmit changes.
    document.querySelectorAll("select[data-autosubmit]").forEach(function (select) {
        select.addEventListener("change", function () {
            if (select.form) { select.form.submit(); }
        });
    });
})();

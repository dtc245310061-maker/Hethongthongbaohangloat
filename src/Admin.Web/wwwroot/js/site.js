document.addEventListener("DOMContentLoaded", function () {
    const loading = document.getElementById("page-loading");

    document.querySelectorAll("form").forEach(function (form) {
        form.addEventListener("submit", function () {
            if (!form.checkValidity || form.checkValidity()) {
                if (loading) {
                    loading.classList.add("show");
                    loading.setAttribute("aria-hidden", "false");
                }

                form.querySelectorAll("button[type='submit']").forEach(function (button) {
                    button.disabled = true;
                });
            }
        });
    });
});

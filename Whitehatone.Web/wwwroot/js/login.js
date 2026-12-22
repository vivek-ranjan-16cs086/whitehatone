(() => {
    const form = document.querySelector("form.login");
    const { Email: email, Password: password } = form.elements;
    const step = document.getElementById("password-step");
    const error = document.getElementById("email-error");
    const submit = form.querySelector("button");

    // Keep the full form usable when JavaScript is unavailable.
    step.hidden = password.disabled = true;
    submit.textContent = "Next";
    form.noValidate = true;

    email.addEventListener("input", () => {
        email.removeAttribute("aria-invalid");
        error.textContent = "";
        if (!step.hidden) password.value = "";
    });

    form.addEventListener("submit", event => {
        if (!email.validity.valid) {
            event.preventDefault();
            error.textContent = email.validity.valueMissing
                ? "Email address is required" : "Enter a valid email address";
            email.setAttribute("aria-invalid", "true");
            email.focus();
        } else if (step.hidden) {
            event.preventDefault();
            step.hidden = password.disabled = false;
            submit.textContent = "Sign in";
            password.focus();
        } else if (!form.reportValidity()) {
            event.preventDefault();
        }
    });
})();

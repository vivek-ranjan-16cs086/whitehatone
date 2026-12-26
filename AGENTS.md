# Admin module standards

These are the owner's standing preferences for future admin work in this project.

- The main dashboard should be an AdminLTE-style overview with clear, grouped shortcuts to all modules permitted for the signed-in user. Keep individual module pages focused on their list or form.
- Do not underline anchor links anywhere on the website, including hover and focus states. Keep visible keyboard focus outlines.

- Keep all admin modules simple, compact, and uncluttered, following the owner's WhitehatRealty Laravel admin examples. Apply this consistently across HR and other admin modules.
- Give each CRUD module three separate page/view files: `Add.cshtml`, `Edit.cshtml`, and `List.cshtml`, corresponding to Laravel's `add.blade.php`, `edit.blade.php`, and `list.blade.php`. Use separate page routes/actions for Add, Edit, and List. Do not combine these into a crowded single page, modal editor, or side panel editor.
- Make List the module's main page: a clear title, a compact toolbar, an Add New link, a readable table, search, and pagination. Keep filters, exports, and column controls compact and include them only where useful.
- Keep Add and Edit focused on the form, with clear Save and Cancel/Back to List actions. Avoid unnecessary cards, dashboards, explanations, and competing controls.
- Place Edit and Delete actions on each list row. Present active/inactive status clearly and allow status changes through a concise action where supported.
- Require a confirmation-library dialog before delete or active/inactive changes. Reuse the shared confirmation implementation consistently (currently `HrUI.confirm` in `Whitehatone.Web/wwwroot/js/management-ui.js`); do not use native browser `confirm()` dialogs or create a separate delete page.
- Execute mutations only after confirmation, retaining server-side authorization, antiforgery protection, validation, and existing record/history safeguards. Cancelling a dialog must leave the record unchanged.
- Treat the WhitehatRealty screenshots as the reference for simplicity and workflow; do not assume that their branding or colors must replace WhitehatOne's branding.
- Apply these standards when creating or changing modules. A request to remember these preferences alone is not a request to rewrite every existing module immediately.

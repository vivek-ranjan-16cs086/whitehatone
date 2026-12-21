const photoForm = document.querySelector("#photo-form");
const upload = document.querySelector("#upload");
const save = document.querySelector("#save-photo");
const preview = document.querySelector("#preview");
const message = photoForm.querySelector("small");
const current = document.querySelector("summary .avatar");
preview.append(current.cloneNode(true));
photoForm.querySelector(".remove-photo").hidden = !current.querySelector("img");
let photo;
upload.onchange = async () => {
    const file = upload.files[0];
    save.disabled = true;
    photo = null;
    preview.replaceChildren(current.cloneNode(true));
    if (!file) return;
    if (file.size > 5 * 1024 * 1024 || !["image/jpeg","image/png","image/webp"].includes(file.type)) {
        message.textContent = "Choose a JPEG, PNG or WebP image up to 5 MB.";
        return;
    }
    upload.disabled = true;
    try {
        const bitmap = await createImageBitmap(file);
        const side = Math.min(bitmap.width, bitmap.height);
        const canvas = document.createElement("canvas");
        canvas.width = canvas.height = 256;
        canvas.getContext("2d").drawImage(bitmap, (bitmap.width-side)/2, (bitmap.height-side)/2, side, side, 0, 0, 256, 256);
        bitmap.close();
        photo = await new Promise(resolve => canvas.toBlob(resolve, "image/png"));
        if (!photo) throw new Error();
        preview.replaceChildren(canvas);
        save.disabled = false;
        message.textContent = "Preview ready. Save to update your profile.";
    } catch {
        message.textContent = "Unable to read this image. Choose another photo.";
    } finally {
        upload.disabled = false;
    }
};
photoForm.addEventListener("formdata", event => {
    if (photo && !event.formData.has("remove")) event.formData.set("image", photo, "avatar.png");
});

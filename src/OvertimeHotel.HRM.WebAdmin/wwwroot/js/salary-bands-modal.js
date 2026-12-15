(function () {
    "use strict";

    const modal = document.getElementById("salaryBandsModal");
    if (!modal || modal.dataset.canEdit !== "true") return;

    const updateUrl = modal.dataset.updateUrl;
    if (!updateUrl) return;

    const dialog = modal.querySelector(".modal-dialog");
    const feedback = modal.querySelector("[data-salary-bands-feedback]");
    const editControls = modal.querySelector("[data-band-edit-controls]");
    const reasonInput = modal.querySelector("[data-band-reason]");
    const viewNote = modal.querySelector("[data-band-view-note]");
    const startBtn = modal.querySelector("[data-band-start-edit]");
    const cancelBtn = modal.querySelector("[data-band-cancel-edit]");
    const saveBtn = modal.querySelector("[data-band-save]");
    const closeBtn = modal.querySelector("[data-band-close]");
    const spinner = modal.querySelector("[data-band-spinner]");
    const tokenInput = modal.querySelector('[data-salary-bands-token] input[name="__RequestVerificationToken"]');
    const rows = Array.from(modal.querySelectorAll("tr[data-salary-band-id]"));

    const formatter = new Intl.NumberFormat("vi-VN");
    let isEditing = false;

    function parseDigits(raw) {
        const digits = String(raw ?? "").replace(/[^\d]/g, "");
        if (!digits) return NaN;
        const value = Number(digits);
        return Number.isSafeInteger(value) ? value : NaN;
    }

    function formatVnd(value) {
        return formatter.format(value);
    }

    function clearErrors() {
        if (feedback) feedback.innerHTML = "";
        for (const row of rows) {
            row.classList.remove("is-band-invalid");
            const errEl = row.querySelector("[data-band-error]");
            if (errEl) {
                errEl.textContent = "";
                errEl.classList.add("d-none");
            }
        }
    }

    function appendAlert(kind, title, messages) {
        if (!feedback) return;
        const alert = document.createElement("div");
        alert.className = `alert alert-${kind} py-2 px-3 small mb-2`;
        alert.setAttribute("role", kind === "danger" ? "alert" : "status");

        if (title) {
            const strong = document.createElement("strong");
            strong.className = "d-block";
            strong.textContent = title;
            alert.appendChild(strong);
        }

        if (messages.length === 1) {
            const p = document.createElement("div");
            p.textContent = messages[0];
            alert.appendChild(p);
        } else if (messages.length > 1) {
            const ul = document.createElement("ul");
            ul.className = "mb-0 ps-3 mt-1";
            for (const msg of messages) {
                const li = document.createElement("li");
                li.textContent = msg;
                ul.appendChild(li);
            }
            alert.appendChild(ul);
        }
        feedback.appendChild(alert);
    }

    function restoreInputsFromDataset() {
        for (const row of rows) {
            const min = Number(row.dataset.min || 0);
            const max = Number(row.dataset.max || 0);
            const minInput = row.querySelector("[data-band-min]");
            const maxInput = row.querySelector("[data-band-max]");
            if (minInput) minInput.value = formatVnd(min);
            if (maxInput) maxInput.value = formatVnd(max);
        }
        if (reasonInput) reasonInput.value = "";
    }

    function setEditMode(editing) {
        isEditing = editing;
        for (const row of rows) {
            row.querySelector("[data-band-view]")?.classList.toggle("d-none", editing);
            row.querySelector("[data-band-edit]")?.classList.toggle("d-none", !editing);
        }
        editControls?.classList.toggle("d-none", !editing);
        viewNote?.classList.toggle("d-none", editing);
        startBtn?.classList.toggle("d-none", editing);
        closeBtn?.classList.toggle("d-none", editing);
        cancelBtn?.classList.toggle("d-none", !editing);
        saveBtn?.classList.toggle("d-none", !editing);
        if (dialog) {
            dialog.classList.toggle("modal-lg", !editing);
            dialog.classList.toggle("modal-xl", editing);
        }
    }

    function setSubmitting(submitting) {
        if (saveBtn) saveBtn.disabled = submitting;
        if (cancelBtn) cancelBtn.disabled = submitting;
        spinner?.classList.toggle("d-none", !submitting);
    }

    function markRowError(bandId, message) {
        const row = rows.find((r) => Number(r.dataset.salaryBandId) === bandId);
        if (!row) return;
        row.classList.add("is-band-invalid");
        const errEl = row.querySelector("[data-band-error]");
        if (errEl) {
            errEl.textContent = message;
            errEl.classList.remove("d-none");
        }
    }

    for (const input of modal.querySelectorAll(".salary-band-input")) {
        input.addEventListener("focus", () => {
            const parsed = parseDigits(input.value);
            if (Number.isFinite(parsed)) input.value = String(parsed);
        });
        input.addEventListener("blur", () => {
            const parsed = parseDigits(input.value);
            if (Number.isFinite(parsed)) input.value = formatVnd(parsed);
        });
    }

    startBtn?.addEventListener("click", () => {
        clearErrors();
        restoreInputsFromDataset();
        setEditMode(true);
        rows[0]?.querySelector("[data-band-min]")?.focus();
    });

    cancelBtn?.addEventListener("click", () => {
        clearErrors();
        restoreInputsFromDataset();
        setEditMode(false);
    });

    saveBtn?.addEventListener("click", async () => {
        clearErrors();

        const reason = (reasonInput?.value || "").trim();
        if (!reason) {
            appendAlert("danger", null, ["Vui lòng nhập lý do điều chỉnh khung lương."]);
            reasonInput?.focus();
            return;
        }

        const payloadBands = [];
        let hasClientError = false;
        for (const row of rows) {
            const id = Number(row.dataset.salaryBandId);
            const min = parseDigits(row.querySelector("[data-band-min]")?.value);
            const max = parseDigits(row.querySelector("[data-band-max]")?.value);
            if (!Number.isFinite(min) || !Number.isFinite(max) || min <= 0) {
                markRowError(id, "Vui lòng nhập số tiền VNĐ hợp lệ lớn hơn 0.");
                hasClientError = true;
            } else if (max < min) {
                markRowError(id, "Lương tối đa phải lớn hơn hoặc bằng lương tối thiểu.");
                hasClientError = true;
            } else {
                payloadBands.push({ maKhungLuong: id, luongToiThieu: min, luongToiDa: max });
            }
        }

        if (hasClientError) {
            appendAlert("danger", null, ["Dữ liệu khung lương chưa hợp lệ. Vui lòng kiểm tra các bậc được đánh dấu."]);
            modal.querySelector(".is-band-invalid")?.scrollIntoView({ behavior: "smooth", block: "center" });
            return;
        }

        setSubmitting(true);
        try {
            const headers = { "Content-Type": "application/json" };
            if (tokenInput?.value) headers["RequestVerificationToken"] = tokenInput.value;

            const response = await fetch(updateUrl, {
                method: "POST",
                headers,
                body: JSON.stringify({ bands: payloadBands, reason })
            });

            const data = await response.json().catch(() => null);
            if (!response.ok) {
                const summaryMessages = [];
                const seen = new Set();
                if (Array.isArray(data?.errors)) {
                    for (const err of data.errors) {
                        if (err.bandId) markRowError(Number(err.bandId), err.message);
                        if (err.message && !seen.has(err.message)) {
                            seen.add(err.message);
                            summaryMessages.push(err.message);
                        }
                    }
                }
                if (summaryMessages.length === 0) {
                    summaryMessages.push(data?.message || "Không thể cập nhật khung lương. Vui lòng thử lại.");
                }
                appendAlert("danger", data?.message || "Không thể lưu khung lương", summaryMessages);
                modal.querySelector(".is-band-invalid")?.scrollIntoView({ behavior: "smooth", block: "center" });
                return;
            }

            if (Array.isArray(data?.bands)) {
                for (const item of data.bands) {
                    const row = rows.find((r) => Number(r.dataset.salaryBandId) === Number(item.id));
                    if (!row) continue;
                    row.dataset.min = String(Math.trunc(Number(item.min)));
                    row.dataset.max = String(Math.trunc(Number(item.max)));
                    const minText = row.querySelector("[data-band-min-text]");
                    const maxText = row.querySelector("[data-band-max-text]");
                    if (minText) minText.textContent = formatVnd(Number(item.min));
                    if (maxText) maxText.textContent = `${formatVnd(Number(item.max))} đ`;
                }
            }

            restoreInputsFromDataset();
            setEditMode(false);
            appendAlert("success", null, [data?.message || "Đã cập nhật khung lương cấp bậc."]);

            const impactParts = [];
            if (Number(data?.belowMinCount) > 0) {
                impactParts.push(`${data.belowMinCount} hợp đồng chính thức đang hưởng lương thấp hơn mức tối thiểu mới`);
            }
            if (Number(data?.aboveMaxCount) > 0) {
                impactParts.push(`${data.aboveMaxCount} hợp đồng không thuộc diện ngoài khung đang hưởng lương cao hơn mức tối đa mới`);
            }
            if (impactParts.length > 0) {
                appendAlert(
                    "warning",
                    "Lưu ý hợp đồng đang hiệu lực:",
                    [`Hiện có ${impactParts.join(" và ")}. Các hợp đồng này giữ nguyên lương hiện tại cho đến khi HR lập Phụ lục lương điều chỉnh.`]
                );
            }
        } catch {
            appendAlert("danger", null, ["Mất kết nối đến máy chủ. Vui lòng thử lại."]);
        } finally {
            setSubmitting(false);
        }
    });

    modal.addEventListener("hidden.bs.modal", () => {
        clearErrors();
        if (isEditing) {
            restoreInputsFromDataset();
            setEditMode(false);
        }
    });
})();

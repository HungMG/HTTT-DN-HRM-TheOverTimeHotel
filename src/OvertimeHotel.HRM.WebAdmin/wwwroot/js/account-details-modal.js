(() => {
    "use strict";
    const dialog = document.getElementById("accountDetailsModal");
    const content = document.getElementById("accountDetailsModalContent");
    if (!dialog || !content || !window.bootstrap) return;
    const modal = bootstrap.Modal.getOrCreateInstance(dialog);
    let requestId = 0;

    const renderSkeleton = () => {
        content.classList.add("account-detail-message");
        content.innerHTML = `
            <div aria-hidden="true">
                <div class="account-detail-skeleton-hero">
                    <div class="account-detail-skeleton-box" style="width: 64px; height: 64px; border-radius: 18px; flex-shrink: 0;"></div>
                    <div class="flex-grow-1">
                        <div class="account-detail-skeleton-box mb-2" style="width: 48%; height: 22px; border-radius: 999px;"></div>
                        <div class="account-detail-skeleton-box" style="width: 72%; height: 18px; border-radius: 999px;"></div>
                    </div>
                </div>
                <div class="account-detail-skeleton-box mb-3" style="height: 132px; background: #e8eef5;"></div>
                <div class="account-detail-skeleton-box" style="height: 154px; background: #e8eef5;"></div>
            </div>
            <span class="visually-hidden">Đang tải thông tin tài khoản...</span>
        `;
    };

    const renderError = (message) => {
        content.classList.add("account-detail-message");
        content.replaceChildren();
        const wrap = document.createElement("div");
        wrap.className = "text-center py-4";
        const icon = document.createElement("div");
        icon.className = "rounded-circle bg-danger bg-opacity-10 text-danger d-inline-flex align-items-center justify-content-center mb-3";
        icon.style.width = "52px";
        icon.style.height = "52px";
        icon.innerHTML = '<i class="bi bi-exclamation-triangle-fill fs-4" aria-hidden="true"></i>';
        const title = document.createElement("h6");
        title.className = "fw-bold text-dark mb-1";
        title.textContent = "Không thể tải hồ sơ tài khoản";
        const desc = document.createElement("p");
        desc.className = "text-muted small mb-0";
        desc.textContent = message;
        wrap.append(icon, title, desc);
        content.appendChild(wrap);
    };

    const openDetails = async (row) => {
        const url = row.dataset.accountDetailsUrl;
        if (!url) return;
        const current = ++requestId;
        renderSkeleton();
        content.setAttribute("aria-busy", "true");
        modal.show();
        try {
            const response = await fetch(url, { headers: { "X-Requested-With": "XMLHttpRequest" } });
            if (response.redirected || response.status === 401 || response.status === 403)
                throw new Error("Phiên đăng nhập không còn hợp lệ hoặc bạn không có quyền xem tài khoản.");
            if (response.status === 404) throw new Error("Không tìm thấy tài khoản này.");
            if (!response.ok) throw new Error("Không thể tải thông tin tài khoản. Vui lòng thử lại.");
            const html = await response.text();
            if (current === requestId) {
                content.classList.remove("account-detail-message");
                content.innerHTML = html;
            }
        } catch (error) {
            if (current === requestId) {
                renderError(error instanceof Error ? error.message : "Không thể tải thông tin tài khoản.");
            }
        } finally {
            if (current === requestId) content.removeAttribute("aria-busy");
        }
    };

    dialog.addEventListener("hidden.bs.modal", () => { requestId++; });
    document.addEventListener("click", (event) => {
        const row = event.target.closest("[data-account-details-url]");
        if (!row) return;
        if (!event.target.closest("[data-account-details-open]") && event.target.closest("button, a, input, select, textarea, form")) return;
        void openDetails(row);
    });
    document.addEventListener("keydown", (event) => {
        if (event.key !== "Enter" && event.key !== " ") return;
        const row = event.target.closest("[data-account-details-url]");
        if (!row || event.target !== row) return;
        event.preventDefault();
        void openDetails(row);
    });
})();

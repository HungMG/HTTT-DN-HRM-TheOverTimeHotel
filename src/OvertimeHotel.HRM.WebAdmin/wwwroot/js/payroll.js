// Popup chi tiết phiếu lương nhiều tab — The OverTime Hotel HRM.
// Nguyên tắc: nạp thân phiếu tại chỗ qua fetch, giữ nguyên header popup và không
// bao giờ rời trang danh sách (Zero Full-Page Reload cho thay đổi trạng thái trong trang).
(function () {
    "use strict";

    var DETAIL_PARTIAL_URL = "/BangLuong/DetailPartial";
    var DETAIL_PAGE_URL = "/BangLuong/Detail";
    var PRINT_PAGE_URL = "/BangLuong/Print";
    var reloadModalPayslip = null;

    // ------------------------------------------------------------------
    // TOAST POPUP THÔNG BÁO HOÀNG GIA (THE OVERTIME HOTEL)
    // ------------------------------------------------------------------
    function initPayrollToasts() {
        var toastStack = document.querySelector(".account-popup-stack");
        if (!toastStack) {
            toastStack = document.createElement("div");
            toastStack.className = "account-popup-stack";
            toastStack.setAttribute("aria-live", "polite");
            toastStack.setAttribute("aria-atomic", "true");
            document.body.appendChild(toastStack);
        }

        function activateToast(toast) {
            if (toast._activated) return;
            toast._activated = true;
            var closeTimer;
            var closeBtn = toast.querySelector("[data-account-toast-close]");
            function closeToast() {
                window.clearTimeout(closeTimer);
                toast.classList.remove("is-visible");
                toast.classList.add("is-leaving");
                window.setTimeout(function () {
                    toast.remove();
                }, 260);
            }

            if (closeBtn) {
                closeBtn.addEventListener("click", closeToast);
            }
            window.requestAnimationFrame(function () {
                toast.classList.add("is-visible");
            });
            closeTimer = window.setTimeout(closeToast, 5200);
        }

        document.querySelectorAll("[data-account-toast]").forEach(activateToast);

        function showToast(message, type) {
            if (!message) return;
            type = type || "success";
            var isSuccess = type === "success";

            var toast = document.createElement("div");
            toast.className = "account-popup account-popup--" + (isSuccess ? "success" : "danger");
            toast.setAttribute("data-account-toast", "");
            toast.setAttribute("role", isSuccess ? "status" : "alert");

            var iconWrap = document.createElement("div");
            iconWrap.className = "account-popup-icon";
            var icon = document.createElement("i");
            icon.className = isSuccess ? "bi bi-check2" : "bi bi-exclamation-lg";
            iconWrap.appendChild(icon);

            var copy = document.createElement("div");
            copy.className = "account-popup-copy";
            var label = document.createElement("small");
            label.textContent = isSuccess ? "Thao tác thành công" : "Không thể thực hiện";
            var text = document.createElement("strong");
            text.textContent = message;
            copy.appendChild(label);
            copy.appendChild(text);

            var close = document.createElement("button");
            close.type = "button";
            close.setAttribute("data-account-toast-close", "");
            close.setAttribute("aria-label", "Đóng thông báo");
            var closeIcon = document.createElement("i");
            closeIcon.className = "bi bi-x-lg";
            close.appendChild(closeIcon);

            var progress = document.createElement("span");
            progress.className = "account-popup-progress";

            toast.appendChild(iconWrap);
            toast.appendChild(copy);
            toast.appendChild(close);
            toast.appendChild(progress);

            toastStack.prepend(toast);
            activateToast(toast);
        }

        function checkDetailToasts(scope) {
            if (!scope) return;
            var detailToasts = scope.querySelectorAll("[data-detail-toast]");
            detailToasts.forEach(function (dt) {
                var tType = dt.getAttribute("data-detail-toast") || "success";
                var tMsg = dt.getAttribute("data-detail-message");
                if (tMsg) {
                    showToast(tMsg, tType);
                }
                dt.remove();
            });
        }

        checkDetailToasts(document);

        window.PayrollUI = window.PayrollUI || {};
        window.PayrollUI.showToast = showToast;
        window.PayrollUI.checkDetailToasts = checkDetailToasts;
    }

    // ------------------------------------------------------------------
    // HỘP THOẠI XÁC NHẬN CHUẨN HOÀNG GIA (THE OVERTIME HOTEL CONFIRM DIALOG)
    // ------------------------------------------------------------------
    function initPayrollConfirmations() {
        var dialog = document.getElementById("payrollConfirmDialog");
        if (!dialog) return;

        var iconEl = document.getElementById("payrollConfirmIcon");
        var eyebrowEl = document.getElementById("payrollConfirmEyebrow");
        var titleEl = document.getElementById("payrollConfirmTitle");
        var messageEl = document.getElementById("payrollConfirmMessage");
        var submitBtn = document.getElementById("payrollConfirmSubmitBtn");

        var pendingResolve = null;

        function closeDialog(result) {
            if (dialog.open) {
                dialog.close();
            }
            if (pendingResolve) {
                var resolve = pendingResolve;
                pendingResolve = null;
                resolve(result);
            }
        }

        function showConfirm(options) {
            options = options || {};
            var title = options.title || "Xác nhận thao tác";
            var message = options.message || "Bạn có chắc chắn muốn thực hiện hành động này?";
            var eyebrow = options.eyebrow || "XÁC NHẬN THAO TÁC";
            var variant = options.variant || "primary";
            var iconClass = options.icon || "bi-question-circle";
            var btnText = options.btnText || "Xác nhận";

            if (titleEl) titleEl.textContent = title;
            if (messageEl) messageEl.textContent = message;
            if (eyebrowEl) eyebrowEl.textContent = eyebrow;

            if (iconEl) {
                iconEl.className = "account-confirm-icon is-" + variant;
                iconEl.innerHTML = '<i class="bi ' + iconClass + '"></i>';
            }

            if (submitBtn) {
                var submitSpan = submitBtn.querySelector("span");
                if (submitSpan) submitSpan.textContent = btnText;
                else submitBtn.textContent = btnText;

                submitBtn.className = "btn rounded-pill px-4 fw-bold";
                if (variant === "danger") {
                    submitBtn.classList.add("btn-danger");
                } else if (variant === "warning") {
                    submitBtn.classList.add("btn-warning", "text-dark");
                } else if (variant === "success") {
                    submitBtn.classList.add("btn-success");
                } else {
                    submitBtn.classList.add("btn-primary");
                }
            }

            if (eyebrowEl) {
                if (variant === "danger") eyebrowEl.style.color = "#b91c2b";
                else if (variant === "warning") eyebrowEl.style.color = "#d97706";
                else if (variant === "success") eyebrowEl.style.color = "#047857";
                else eyebrowEl.style.color = "#3155a6";
            }

            return new Promise(function (resolve) {
                pendingResolve = resolve;
                if (typeof dialog.showModal === "function") {
                    dialog.showModal();
                } else {
                    var fallback = window.confirm(title + "\n\n" + message);
                    resolve(fallback);
                    pendingResolve = null;
                }
            });
        }

        dialog.querySelectorAll("[data-payroll-confirm-cancel]").forEach(function (btn) {
            btn.addEventListener("click", function () {
                closeDialog(false);
            });
        });

        if (submitBtn) {
            submitBtn.addEventListener("click", function () {
                closeDialog(true);
            });
        }

        dialog.addEventListener("click", function (event) {
            if (event.target === dialog) {
                closeDialog(false);
            }
        });

        dialog.addEventListener("cancel", function () {
            closeDialog(false);
        });

        window.PayrollUI = window.PayrollUI || {};
        window.PayrollUI.confirm = showConfirm;

        document.addEventListener("click", function (event) {
            var trigger = event.target.closest("[data-confirm-title]");
            if (!trigger) return;

            if (trigger._isConfirmed) {
                delete trigger._isConfirmed;
                return;
            }

            event.preventDefault();
            event.stopPropagation();
            event.stopImmediatePropagation();

            var title = trigger.getAttribute("data-confirm-title");
            var message = trigger.getAttribute("data-confirm-message");
            var eyebrow = trigger.getAttribute("data-confirm-eyebrow");
            var variant = trigger.getAttribute("data-confirm-variant");
            var icon = trigger.getAttribute("data-confirm-icon");
            var btnText = trigger.getAttribute("data-confirm-btn");

            showConfirm({
                title: title,
                message: message,
                eyebrow: eyebrow,
                variant: variant,
                icon: icon,
                btnText: btnText
            }).then(function (confirmed) {
                if (confirmed) {
                    trigger._isConfirmed = true;
                    var form = trigger.closest("form");
                    if (form && (trigger.type === "submit" || trigger.tagName === "BUTTON")) {
                        if (typeof form.requestSubmit === "function") {
                            form.requestSubmit(trigger);
                        } else {
                            form.submit();
                        }
                    } else if (trigger.tagName === "A" && trigger.href) {
                        window.location.href = trigger.href;
                    } else {
                        trigger.click();
                    }
                }
            });
        }, true);
    }

    // ------------------------------------------------------------------
    // LỌC / TÌM KIẾM TẠI CHỖ: chỉ nạp lại khối danh sách lương bên dưới.
    // Header, breadcrumb, stepper, thẻ KPI và chính bộ lọc giữ nguyên —
    // không có lần reload toàn trang nào (rule 4 coding-style).
    // ------------------------------------------------------------------
    function initListRefresh() {
        var filterForm = document.querySelector("[data-payroll-filter-form]");
        var listRegion = document.querySelector("[data-payroll-list]");
        if (!filterForm || !listRegion) return;

        var results = listRegion.querySelector("[data-payroll-results]");
        var loading = listRegion.querySelector("[data-payroll-loading]");
        var countBadge = document.querySelector("[data-payroll-count]");
        var clearBtn = document.querySelector("[data-payroll-clear]");
        var kpiRow = document.querySelector("[data-payroll-kpi]");
        if (!results) return;

        var activeRequest = null;

        function buildFilterUrl() {
            var basePath = filterForm.getAttribute("action") || window.location.pathname;
            var url = new URL(basePath, window.location.origin);
            new FormData(filterForm).forEach(function (value, key) {
                var normalized = String(value).trim();
                if (normalized) url.searchParams.set(key, normalized);
            });
            return url;
        }

        function setLoading(isLoading) {
            if (loading) {
                // Overlay mờ dần bằng opacity nên phải bỏ `hidden` trước khi bật
                // class is-visible, và chỉ ẩn lại sau khi transition kết thúc.
                if (isLoading) {
                    loading.hidden = false;
                    void loading.offsetWidth;
                }
                loading.classList.toggle("is-visible", isLoading);
                loading.setAttribute("aria-hidden", isLoading ? "false" : "true");
                if (!isLoading) {
                    window.setTimeout(function () {
                        if (!loading.classList.contains("is-visible")) loading.hidden = true;
                    }, 240);
                }
            }
            results.classList.toggle("is-updating", isLoading);
        }

        /**
         * Đếm lại 4 thẻ KPI theo số mới. applyCountUp của site.js không xuất ra
         * window, nên gọi thẳng window.animateCountUp và tự chạy hào quang vàng kim.
         */
        function refreshKpi(nextDocument) {
            if (!kpiRow) return;
            var nextKpis = nextDocument.querySelectorAll("[data-payroll-kpi] [data-count-to]");
            var currentKpis = kpiRow.querySelectorAll("[data-count-to]");
            currentKpis.forEach(function (card, index) {
                var next = nextKpis[index];
                if (!next) return;
                var from = card.getAttribute("data-count-to");
                var to = next.getAttribute("data-count-to");
                // Số không đổi thì để yên, tránh nhấp nháy vô cớ.
                if (from === to) return;
                card.setAttribute("data-count-to", to);
                var suffix = next.textContent.slice(next.textContent.replace(/\D+$/, "").length);
                // animateCountUp lấy hậu tố đơn vị (" người", " đ") và giá trị chốt
                // cuối từ chính textContent lúc gọi, nên phải đặt sẵn giá trị MỚI kèm
                // hậu tố trước, rồi mới cho số chạy từ giá trị cũ sang giá trị mới.
                card.textContent = to + suffix;
                if (window.animateCountUp) window.animateCountUp(card, from, to, 700);
                var box = card.closest(".payroll-kpi-card");
                if (box && window.setTimeout) {
                    box.classList.add("kpi-pulse-active");
                    window.setTimeout(function () { box.classList.remove("kpi-pulse-active"); }, 900);
                }
            });
        }

        function syncClearButton() {
            if (!clearBtn) return;
            // Chỉ xét đúng hai trường lọc của người dùng. Không quét cả FormData vì
            // form còn mang thang/nam ẩn — chúng luôn khác rỗng nên nút X sẽ không
            // bao giờ ẩn được.
            var select = filterForm.querySelector("select[name='department']");
            var keyword = filterForm.querySelector("input[name='keyword']");
            var hasFilter =
                (select && select.value.trim() !== "") ||
                (keyword && keyword.value.trim() !== "");
            clearBtn.classList.toggle("d-none", !hasFilter);
        }

        function refreshResults(url) {
            if (activeRequest) activeRequest.abort();
            var controller = new AbortController();
            activeRequest = controller;
            var signal = controller.signal;

            setLoading(true);

            return fetch(url.toString(), {
                headers: { "X-Requested-With": "XMLHttpRequest", Accept: "text/html" },
                credentials: "same-origin",
                signal: signal
            })
                .then(function (response) {
                    if (!response.ok) throw new Error("Không thể cập nhật danh sách lương.");
                    return response.text();
                })
                .then(function (html) {
                    // HTML trả về là dữ liệu, không phải lệnh.
                    var nextDocument = new DOMParser().parseFromString(html, "text/html");
                    var nextResults = nextDocument.querySelector("[data-payroll-results]");
                    if (!nextResults) throw new Error("Dữ liệu trả về không hợp lệ.");

                    // Đồng bộ lại select phòng ban (danh mục có thể vừa đổi) mà không
                    // dựng lại form — giữ nguyên con trỏ và trạng thái focus của người dùng.
                    var nextSelect = nextDocument.querySelector("[data-payroll-filter-form] select[name='department']");
                    var currentSelect = filterForm.querySelector("select[name='department']");
                    if (nextSelect && currentSelect) currentSelect.innerHTML = nextSelect.innerHTML;

                    var keywordInput = filterForm.querySelector("input[name='keyword']");
                    if (keywordInput) keywordInput.value = url.searchParams.get("keyword") || "";

                    results.innerHTML = nextResults.innerHTML;

                    var nextBadge = nextDocument.querySelector("[data-payroll-count]");
                    if (countBadge && nextBadge) countBadge.textContent = nextBadge.textContent.trim();

                    // Nút X của danh sách cũ nằm trong form (không bị thay) — chỉ cần
                    // bật/tắt theo việc có bộ lọc hay không.
                    syncClearButton();

                    window.history.replaceState({}, "", url.toString());

                    results.classList.remove("payroll-list-enter");
                    void results.offsetWidth;
                    results.classList.add("payroll-list-enter");

                    refreshKpi(nextDocument);
                })
                .catch(function (error) {
                    if (error && error.name === "AbortError") return;
                    // Mất kết nối thì quay về hành vi cũ: điều hướng thật để không
                    // hiển thị danh sách cũ mà người dùng tưởng là mới.
                    window.location.href = url.toString();
                })
                .finally(function () {
                    if (activeRequest === controller) {
                        activeRequest = null;
                        setLoading(false);
                    }
                });
        }

        // Chọn phòng ban: onchange gọi requestSubmit() -> submit, chặn ở đây để nạp tại chỗ.
        filterForm.addEventListener("submit", function (event) {
            event.preventDefault();
            refreshResults(buildFilterUrl());
        });

        // Nút xóa bộ lọc: xóa ngay trên form rồi nạp tại chỗ, không rời trang.
        if (clearBtn) {
            clearBtn.addEventListener("click", function (event) {
                event.preventDefault();
                var select = filterForm.querySelector("select[name='department']");
                var keyword = filterForm.querySelector("input[name='keyword']");
                if (select) select.value = "";
                if (keyword) keyword.value = "";
                refreshResults(buildFilterUrl());
            });
        }
    }

    // ------------------------------------------------------------------
    // CHUYỂN TAB PHIẾU LƯƠNG: hỗ trợ cả trên trang chi tiết lẫn popup modal.
    // ------------------------------------------------------------------
    function switchPayslipTab(tab) {
        if (!tab) return;
        var tabList = tab.closest(".payslip-tabs");
        if (!tabList) return;
        var target = tab.getAttribute("aria-controls");
        var scope = tab.closest(".payslip-detail-body") || tab.closest("#payslipDetailModal") || document;
        var pane = target ? scope.querySelector("#" + CSS.escape(target)) : null;
        if (!pane) return;

        tabList.querySelectorAll(".payslip-tab").forEach(function (t) {
            var active = t === tab;
            t.classList.toggle("is-active", active);
            t.setAttribute("aria-selected", active ? "true" : "false");
            t.tabIndex = active ? 0 : -1;
        });

        var panesContainer = scope.querySelector(".payslip-tab-panes");
        if (panesContainer) {
            panesContainer.querySelectorAll(".payslip-pane").forEach(function (p) {
                var active = p === pane;
                p.classList.toggle("is-active", active);
                if (active) p.removeAttribute("hidden");
                else p.setAttribute("hidden", "");
            });
        }
    }

    function initTabSwitching() {
        document.addEventListener("click", function (event) {
            var tab = event.target.closest(".payslip-tab");
            if (!tab) return;
            event.preventDefault();
            switchPayslipTab(tab);
        });

        // Tự động kích hoạt tab nếu trên URL có tham số ?tab=... hoặc #...
        var urlParams = new URLSearchParams(window.location.search);
        var tabKey = urlParams.get("tab") || (window.location.hash ? window.location.hash.replace("#", "") : "");
        if (tabKey) {
            var targetTab = document.querySelector(".payslip-tab[data-payslip-tab='" + CSS.escape(tabKey) + "']");
            if (targetTab) {
                switchPayslipTab(targetTab);
            }
        }
    }

    // ------------------------------------------------------------------
    // ĐỔI KỲ LƯƠNG (THÁNG / NĂM) CHO CÙNG NHÂN VIÊN TRONG POPUP & TRANG RIÊNG
    // ------------------------------------------------------------------
    function initPeriodSwitching() {
        document.addEventListener("change", function (event) {
            var control = event.target.closest("[data-payslip-period-month], [data-payslip-period-year]");
            if (!control) return;

            var switcher = control.closest("[data-payslip-period-switcher]");
            if (!switcher) return;

            var periods = [];
            try {
                periods = JSON.parse(switcher.getAttribute("data-payslip-periods") || "[]");
            } catch (e) {
                return;
            }
            if (!Array.isArray(periods) || periods.length === 0) return;

            var yearSelect = switcher.querySelector("[data-payslip-period-year]");
            var monthSelect = switcher.querySelector("[data-payslip-period-month]");
            if (!yearSelect || !monthSelect) return;

            var selectedYear = parseInt(yearSelect.value, 10);
            var selectedMonth = parseInt(monthSelect.value, 10);
            var targetPeriod = null;

            if (control === yearSelect) {
                targetPeriod = periods.find(function (p) {
                    return p.nam === selectedYear && p.thang === selectedMonth;
                }) || periods.find(function (p) {
                    return p.nam === selectedYear;
                });
            } else {
                targetPeriod = periods.find(function (p) {
                    return p.nam === selectedYear && p.thang === selectedMonth;
                });
            }

            var currentId = switcher.getAttribute("data-current-payslip-id");
            if (!targetPeriod || String(targetPeriod.id) === String(currentId)) return;

            var tabsBar = switcher.closest(".payslip-tabs");
            var activeTab = tabsBar ? tabsBar.querySelector(".payslip-tab.is-active") : null;
            var activeTabKey = activeTab ? (activeTab.getAttribute("data-payslip-tab") || "tongquan") : "tongquan";

            if (switcher.closest("#payslipDetailModal") && typeof reloadModalPayslip === "function") {
                reloadModalPayslip(targetPeriod.id, activeTabKey);
            } else {
                window.location.href = DETAIL_PAGE_URL + "/" + encodeURIComponent(targetPeriod.id)
                    + "?tab=" + encodeURIComponent(activeTabKey);
            }
        });
    }

    function initModal() {
        var modal = document.getElementById("payslipDetailModal");
        if (!modal) return;

        var body = modal.querySelector("[data-payslip-body]");
        var loading = modal.querySelector("[data-payslip-loading]");
        var errorBox = modal.querySelector("[data-payslip-error]");
        var headerName = modal.querySelector("[data-payslip-name]");
        var headerCode = modal.querySelector("[data-payslip-code]");
        var headerDept = modal.querySelector("[data-payslip-dept]");
        var headerRole = modal.querySelector("[data-payslip-role]");
        var avatar = modal.querySelector("[data-payslip-avatar]");
        var printBtn = modal.querySelector("[data-payslip-print]");
        var pageLink = modal.querySelector("[data-payslip-page-link]");
        if (!body || !printBtn) return;

        var bootstrapModal = window.bootstrap && window.bootstrap.Modal
            ? new window.bootstrap.Modal(modal)
            : null;

        var activeRequest = null;

        function setHeaderLinks(id, tabKey) {
            if (!id) return;
            printBtn.setAttribute("data-payslip-href", PRINT_PAGE_URL + "/" + encodeURIComponent(id));
            printBtn.classList.remove("d-none");

            if (pageLink) {
                var pageUrl = DETAIL_PAGE_URL + "/" + encodeURIComponent(id)
                    + (tabKey ? "?tab=" + encodeURIComponent(tabKey) : "");
                pageLink.setAttribute("href", pageUrl);
                pageLink.classList.remove("d-none");
            }
        }

        function setHeaderFromRow(row) {
            var name = row.getAttribute("data-payslip-name") || "Phiếu lương";
            headerName.textContent = name;
            headerCode.textContent = row.getAttribute("data-payslip-code") || "—";
            headerDept.textContent = row.getAttribute("data-payslip-dept") || "";
            headerRole.textContent = row.getAttribute("data-payslip-role") || "";
            avatar.textContent = name.trim().split(" ").pop().charAt(0).toUpperCase();

            var printUrl = row.getAttribute("data-payslip-print");
            if (printUrl) {
                printBtn.setAttribute("data-payslip-href", printUrl);
                printBtn.classList.remove("d-none");
            } else {
                printBtn.classList.add("d-none");
            }

            var pageUrl = row.getAttribute("data-payslip-page");
            if (pageLink && pageUrl) {
                pageLink.setAttribute("href", pageUrl);
                pageLink.classList.remove("d-none");
            } else if (pageLink) {
                pageLink.classList.add("d-none");
            }
        }

        function showLoading() {
            loading.hidden = false;
            body.hidden = true;
            body.innerHTML = "";
            errorBox.classList.add("d-none");
            errorBox.textContent = "";
        }

        function loadPayslipDetail(id, preserveTabKey) {
            if (!id) return;

            setHeaderLinks(id, preserveTabKey);
            showLoading();

            if (activeRequest) activeRequest.abort();
            var controller = new AbortController();
            activeRequest = controller;

            fetch(DETAIL_PARTIAL_URL + "?id=" + encodeURIComponent(id), {
                headers: { "X-Requested-With": "XMLHttpRequest" },
                credentials: "same-origin",
                signal: controller.signal
            })
                .then(function (response) {
                    if (!response.ok) throw new Error("HTTP " + response.status);
                    return response.text();
                })
                .then(function (html) {
                    // Trang trả về là HTML phiếu lương; nội dung là dữ liệu, không phải lệnh.
                    body.innerHTML = html;
                    // Thẻ <script> JS chèn qua innerHTML không tự chạy — chép lại thủ công (bỏ qua JSON metadata).
                    body.querySelectorAll("script").forEach(function (old) {
                        if (old.type && old.type !== "text/javascript" && old.type !== "module") return;
                        var s = document.createElement("script");
                        if (old.type) s.type = old.type;
                        if (old.src) s.src = old.src;
                        else s.textContent = old.textContent;
                        old.replaceWith(s);
                    });
                    body.hidden = false;
                    loading.hidden = true;
                    activeRequest = null;

                    if (preserveTabKey) {
                        var tab = body.querySelector(".payslip-tab[data-payslip-tab='" + CSS.escape(preserveTabKey) + "']");
                        if (tab) switchPayslipTab(tab);
                    }
                    if (window.PayrollUI && typeof window.PayrollUI.checkDetailToasts === "function") {
                        window.PayrollUI.checkDetailToasts(body);
                    }
                })
                .catch(function (err) {
                    if (err && err.name === "AbortError") return;
                    loading.hidden = true;
                    errorBox.textContent = "Không tải được chi tiết phiếu lương. Vui lòng thử lại.";
                    errorBox.classList.remove("d-none");
                    activeRequest = null;
                });
        }

        reloadModalPayslip = function (nextId, preserveTabKey) {
            loadPayslipDetail(nextId, preserveTabKey);
        };

        function openDetail(row) {
            var id = row.getAttribute("data-payslip-id");
            if (!id) return;

            setHeaderFromRow(row);
            if (bootstrapModal) bootstrapModal.show();
            loadPayslipDetail(id, null);
        }

        // Mở popup khi bấm vào dòng hoặc tên nhân viên (chặn điều hướng mặc định).
        document.addEventListener("click", function (event) {
            var trigger = event.target.closest("[data-payslip-id]");
            if (!trigger) return;
            if (!trigger.hasAttribute("data-payslip-trigger") && event.target.closest(".btn, button")) return;
            event.preventDefault();
            openDetail(trigger);
        });

        printBtn.addEventListener("click", function () {
            var href = printBtn.getAttribute("data-payslip-href");
            if (href) window.open(href, "_blank", "noopener");
        });

        // Đóng popup thì xả nội dung để lần mở sau nạp lại số liệu mới.
        modal.addEventListener("hidden.bs.modal", function () {
            if (activeRequest) {
                activeRequest.abort();
                activeRequest = null;
            }
            body.innerHTML = "";
            body.hidden = false;
            loading.hidden = true;
            errorBox.classList.add("d-none");
        });
    }

    // ------------------------------------------------------------------
    // POPUP CON: CHI TIẾT SỰ KIỆN & NHẬT KÝ CHẤM CÔNG TRONG PHIẾU LƯƠNG
    // ------------------------------------------------------------------
    function initSubModals() {
        var eventModalEl = document.getElementById("payslipEventDetailModal");
        var attModalEl = document.getElementById("payslipAttendanceLogModal");

        function bumpBackdropZIndex() {
            var backdrops = document.querySelectorAll(".modal-backdrop");
            if (backdrops.length > 1) {
                backdrops[backdrops.length - 1].style.zIndex = "1065";
            }
        }

        [eventModalEl, attModalEl].forEach(function (el) {
            if (!el) return;
            el.addEventListener("shown.bs.modal", bumpBackdropZIndex);
        });

        // 1. Popup chi tiết sự kiện
        if (eventModalEl && window.bootstrap && window.bootstrap.Modal) {
            var eventModal = window.bootstrap.Modal.getOrCreateInstance(eventModalEl);
            var evTitle = document.getElementById("payslipEventDetailTitle");
            var evPageLink = document.getElementById("payslipEventDetailPageLink");
            var evLoading = document.getElementById("payslipEventDetailLoading");
            var evError = document.getElementById("payslipEventDetailError");
            var evBody = document.getElementById("payslipEventDetailBody");
            var evController = null;

            function selectEventSection(root, section) {
                if (!root) return;
                root.dataset.activeSection = section;
                root.querySelectorAll("[data-details-pane]").forEach(function (pane) {
                    pane.hidden = pane.dataset.detailsPane !== section;
                });
                root.querySelectorAll("[data-details-section]").forEach(function (btn) {
                    btn.setAttribute("aria-pressed", String(btn.dataset.detailsSection === section));
                });
            }

            evBody.addEventListener("click", function (e) {
                var secBtn = e.target.closest("[data-details-section]");
                if (!secBtn) return;
                var root = evBody.querySelector("[data-event-details]");
                selectEventSection(root, secBtn.dataset.detailsSection);
            });

            document.addEventListener("click", function (e) {
                var trigger = e.target.closest("[data-payslip-event-url]");
                if (!trigger) return;
                e.preventDefault();

                var url = trigger.getAttribute("data-payslip-event-url");
                var pageUrl = trigger.getAttribute("data-payslip-event-page");
                var title = trigger.getAttribute("data-payslip-event-title") || "Chi tiết sự kiện";

                if (evTitle) evTitle.textContent = title;
                if (evPageLink) {
                    if (pageUrl) {
                        evPageLink.href = pageUrl;
                        evPageLink.classList.remove("d-none");
                    } else {
                        evPageLink.classList.add("d-none");
                    }
                }

                evBody.innerHTML = "";
                evError.classList.add("d-none");
                evLoading.hidden = false;
                eventModal.show();

                if (evController) evController.abort();
                evController = new AbortController();

                fetch(url, {
                    headers: { "X-Requested-With": "XMLHttpRequest" },
                    credentials: "same-origin",
                    signal: evController.signal
                })
                    .then(function (r) {
                        if (!r.ok) throw new Error("HTTP " + r.status);
                        return r.text();
                    })
                    .then(function (html) {
                        evBody.innerHTML = html;
                        evLoading.hidden = true;
                        evController = null;
                        var root = evBody.querySelector("[data-event-details]");
                        if (root) {
                            var name = root.getAttribute("data-event-name");
                            if (name && evTitle) evTitle.textContent = name;
                            selectEventSection(root, root.dataset.activeSection || "overview");
                        }
                    })
                    .catch(function (err) {
                        if (err && err.name === "AbortError") return;
                        evLoading.hidden = true;
                        evError.textContent = "Không tải được chi tiết sự kiện. Vui lòng thử lại.";
                        evError.classList.remove("d-none");
                        evController = null;
                    });
            });

            eventModalEl.addEventListener("hidden.bs.modal", function () {
                if (evController) {
                    evController.abort();
                    evController = null;
                }
                evBody.innerHTML = "";
                evError.classList.add("d-none");
                evLoading.hidden = true;
            });
        }

        // 2. Popup nhật ký chấm công tháng của nhân viên
        if (attModalEl && window.bootstrap && window.bootstrap.Modal) {
            var attModal = window.bootstrap.Modal.getOrCreateInstance(attModalEl);
            var attTitle = document.getElementById("payslipAttendanceLogTitle");
            var attSubtitle = document.getElementById("payslipAttendanceLogSubtitle");
            var attPageLink = document.getElementById("payslipAttendanceLogPageLink");
            var attSummary = document.getElementById("payslipAttendanceLogSummary");
            var attLoading = document.getElementById("payslipAttendanceLogLoading");
            var attError = document.getElementById("payslipAttendanceLogError");
            var attBody = document.getElementById("payslipAttendanceLogBody");
            var attController = null;
            var currentAttBaseUrl = null;
            var prevChangePage = window.changeAttendancePage;

            function renderAttendanceSummary(scope) {
                if (!attSummary) return;
                var meta = scope.querySelector("#attendancePartialMeta");
                if (!meta) {
                    attSummary.classList.add("d-none");
                    attSummary.innerHTML = "";
                    return;
                }
                var badges = [
                    { label: "Tổng ca", val: meta.dataset.total || "0", cls: "bg-light text-dark border" },
                    { label: "Đã quẹt thẻ", val: meta.dataset.checkedIn || "0", cls: "bg-primary bg-opacity-10 text-primary border border-primary-subtle" },
                    { label: "Đúng giờ", val: meta.dataset.onTime || "0", cls: "bg-success bg-opacity-10 text-success border border-success-subtle" },
                    { label: "Đi trễ", val: meta.dataset.late || "0", cls: "bg-warning bg-opacity-10 text-warning-emphasis border border-warning-subtle" },
                    { label: "Về sớm", val: meta.dataset.early || "0", cls: "bg-danger bg-opacity-10 text-danger border border-danger-subtle" },
                    { label: "Tổng giờ làm", val: (meta.dataset.hours || "0") + "h", cls: "bg-light text-dark border font-monospace" },
                    { label: "OT", val: (meta.dataset.ot || "0") + "h", cls: "bg-info bg-opacity-10 text-info-emphasis border border-info-subtle font-monospace" }
                ];
                attSummary.innerHTML = badges.map(function (b) {
                    return '<span class="badge rounded-pill px-3 py-2 ' + b.cls + '">' + b.label + ': <strong>' + b.val + '</strong></span>';
                }).join("");
                attSummary.classList.remove("d-none");
            }

            function loadAttendancePage(url) {
                attBody.innerHTML = "";
                attError.classList.add("d-none");
                if (attSummary) attSummary.classList.add("d-none");
                attLoading.hidden = false;

                if (attController) attController.abort();
                attController = new AbortController();

                fetch(url, {
                    headers: { "X-Requested-With": "XMLHttpRequest" },
                    credentials: "same-origin",
                    signal: attController.signal
                })
                    .then(function (r) {
                        if (!r.ok) throw new Error("HTTP " + r.status);
                        return r.text();
                    })
                    .then(function (html) {
                        attBody.innerHTML = html;
                        attLoading.hidden = true;
                        attController = null;
                        renderAttendanceSummary(attBody);
                    })
                    .catch(function (err) {
                        if (err && err.name === "AbortError") return;
                        attLoading.hidden = true;
                        attError.textContent = "Không tải được nhật ký chấm công. Vui lòng thử lại.";
                        attError.classList.remove("d-none");
                        attController = null;
                    });
            }

            document.addEventListener("click", function (e) {
                var trigger = e.target.closest("[data-payslip-attendance-url]");
                if (!trigger) return;
                e.preventDefault();

                currentAttBaseUrl = trigger.getAttribute("data-payslip-attendance-url");
                var fullUrl = trigger.getAttribute("data-payslip-attendance-full-url");
                var title = trigger.getAttribute("data-payslip-attendance-title") || "Nhật ký chấm công";
                var subtitle = trigger.getAttribute("data-payslip-attendance-subtitle") || "";

                if (attTitle) attTitle.textContent = title;
                if (attSubtitle) attSubtitle.textContent = subtitle;
                if (attPageLink) {
                    if (fullUrl) {
                        attPageLink.href = fullUrl;
                        attPageLink.classList.remove("d-none");
                    } else {
                        attPageLink.classList.add("d-none");
                    }
                }

                window.changeAttendancePage = function (p) {
                    if (!currentAttBaseUrl) return;
                    var sep = currentAttBaseUrl.indexOf("?") >= 0 ? "&" : "?";
                    loadAttendancePage(currentAttBaseUrl + sep + "page=" + encodeURIComponent(p));
                };

                attModal.show();
                loadAttendancePage(currentAttBaseUrl);
            });

            attModalEl.addEventListener("hidden.bs.modal", function () {
                if (attController) {
                    attController.abort();
                    attController = null;
                }
                attBody.innerHTML = "";
                if (attSummary) {
                    attSummary.innerHTML = "";
                    attSummary.classList.add("d-none");
                }
                attError.classList.add("d-none");
                attLoading.hidden = true;
                currentAttBaseUrl = null;
                window.changeAttendancePage = prevChangePage;
            });
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", function () {
            initPayrollToasts();
            initPayrollConfirmations();
            initListRefresh();
            initTabSwitching();
            initPeriodSwitching();
            initModal();
            initSubModals();
        });
    } else {
        initPayrollToasts();
        initPayrollConfirmations();
        initListRefresh();
        initTabSwitching();
        initPeriodSwitching();
        initModal();
        initSubModals();
    }
})();

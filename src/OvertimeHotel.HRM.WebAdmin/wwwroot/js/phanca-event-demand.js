    (function () {
        let quickEvState = { maDuAn: 0, deptCode: '', suggestedMaCa: null, dirty: false };

        function escEv(str) {
            return String(str ?? '')
                .replace(/&/g, '&amp;')
                .replace(/</g, '&lt;')
                .replace(/>/g, '&gt;')
                .replace(/"/g, '&quot;')
                .replace(/'/g, '&#39;');
        }

        // Hàm chuyển toàn bộ Modal sự kiện ra ngoài document.body để không bị kẹt sau backdrop
        function teleportEventModalsToBody() {
            const modals = document.querySelectorAll('[data-event-demand-modal="true"]');
            modals.forEach(function (m) {
                if (m.parentElement !== document.body) {
                    const id = m.id;
                    if (id) {
                        const existing = document.querySelector('body > #' + id);
                        if (existing && existing !== m) {
                            existing.remove();
                        }
                    }
                    document.body.appendChild(m);
                }
            });
        }

        teleportEventModalsToBody();
        if (document.readyState === 'loading') {
            document.addEventListener('DOMContentLoaded', teleportEventModalsToBody);
        }

        const quickModalElInit = document.getElementById('modalQuickEventAssign');
        if (quickModalElInit) {
            quickModalElInit.addEventListener('hidden.bs.modal', function () {
                if (quickEvState.dirty) {
                    quickEvState.dirty = false;
                    window.location.reload();
                }
            });
        }

        window.openEventDemandModal = function (eventId) {
            teleportEventModalsToBody();
            const modalEl = document.getElementById('modalEventDemand_' + eventId);
            if (!modalEl) {
                console.warn('Không tìm thấy modal sự kiện #' + eventId);
                return;
            }
            if (modalEl.parentElement !== document.body) {
                document.body.appendChild(modalEl);
            }
            const modalInstance = bootstrap.Modal.getOrCreateInstance(modalEl);
            modalInstance.show();
        };

        window.openQuickEventStaffModal = async function (maDuAn, deptCode, parentModalId) {
            if (parentModalId) {
                const parentEl = document.getElementById(parentModalId);
                if (parentEl) {
                    const pInst = bootstrap.Modal.getInstance(parentEl);
                    if (pInst) pInst.hide();
                }
            }
            teleportEventModalsToBody();
            quickEvState.maDuAn = maDuAn;
            quickEvState.deptCode = deptCode || '';
            quickEvState.suggestedMaCa = null;

            const modalEl = document.getElementById('modalQuickEventAssign');
            if (!modalEl) return;
            if (modalEl.parentElement !== document.body) document.body.appendChild(modalEl);

            const alertBox = document.getElementById('quickEvAlertBox');
            if (alertBox) { alertBox.classList.add('d-none'); alertBox.innerHTML = ''; }
            const onList = document.getElementById('quickEvOnShiftList');
            if (onList) onList.innerHTML = '<div class="text-center py-3 text-muted small"><span class="spinner-border spinner-border-sm me-2 text-primary"></span>Đang tự động nạp nhân viên trực ca...</div>';
            const freeList = document.getElementById('quickEvFreeList');
            if (freeList) freeList.innerHTML = '';

            setTimeout(function () {
                bootstrap.Modal.getOrCreateInstance(modalEl).show();
            }, parentModalId ? 180 : 0);

            await reloadQuickEventStaffData();
        };

        async function reloadQuickEventStaffData() {
            const onList = document.getElementById('quickEvOnShiftList');
            const freeList = document.getElementById('quickEvFreeList');
            const roleSel = document.getElementById('quickEvRoleSelect');
            try {
                const url = `/PhanCa/GetEventQuickStaffAjax?maDuAn=${encodeURIComponent(quickEvState.maDuAn)}&deptCode=${encodeURIComponent(quickEvState.deptCode)}`;
                const res = await fetch(url);
                const data = await res.json();
                if (!data || !data.success) {
                    if (onList) onList.innerHTML = `<div class="alert alert-danger mb-0 small">${escEv(data?.message || 'Không thể tải danh sách nhân sự.')}</div>`;
                    return;
                }

                const sk = data.suKien;
                const isLocked = !!data.isLocked;
                document.getElementById('quickEvTitle').textContent = `#${sk.maDuAn} · ${sk.tenDuAn}`;
                document.getElementById('quickEvSubtitle').textContent = `Ngày ${sk.ngayHienThi} (${sk.khungGio})`;
                document.getElementById('quickEvDeptBadge').textContent = sk.deptLabel;

                const alertBox = document.getElementById('quickEvAlertBox');
                if (alertBox) {
                    if (isLocked) {
                        alertBox.className = 'alert alert-secondary border py-2 px-3 small mb-2 d-flex align-items-center gap-2';
                        alertBox.innerHTML = `<i class="bi bi-lock-fill text-secondary"></i><span>${escEv(data.lockReason || 'Sự kiện đã khóa phân công nhân sự.')}</span>`;
                    } else if (!quickEvState.dirty) {
                        alertBox.className = 'd-none mb-2';
                        alertBox.innerHTML = '';
                    }
                }
                if (roleSel) roleSel.disabled = isLocked;

                quickEvState.suggestedMaCa = data.caGoiY ? data.caGoiY.maCa : null;
                const shiftLabelEl = document.getElementById('quickEvSuggestedShiftName');
                if (shiftLabelEl) shiftLabelEl.textContent = data.caGoiY ? `${data.caGoiY.tenCa} (${data.caGoiY.khungGio})` : 'ca phù hợp';

                // Render roles
                const prevRole = roleSel ? roleSel.value : '';
                const roles = data.roles || [];
                if (roleSel) {
                    roleSel.innerHTML = roles.map(r => {
                        const suffix = r.canThiet > 0 ? ` (${r.daGan}/${r.canThiet}${r.conThieu > 0 ? ` · thiếu ${r.conThieu}` : ' · đủ'})` : ` (đã gán ${r.daGan})`;
                        return `<option value="${escEv(r.vaiTro)}">${escEv(r.vaiTro)}${suffix}</option>`;
                    }).join('');
                    const firstUnfilled = roles.find(r => r.conThieu > 0);
                    if (prevRole && roles.some(r => r.vaiTro === prevRole)) roleSel.value = prevRole;
                    else if (firstUnfilled) roleSel.value = firstUnfilled.vaiTro;
                }

                // Render On-Shift Staff
                const onStaff = data.onShiftStaff || [];
                document.getElementById('quickEvOnShiftCount').textContent = onStaff.length + ' người';
                if (onStaff.length === 0) {
                    onList.innerHTML = '<div class="text-center py-2.5 text-muted small">Chưa có nhân viên nào của bộ phận này đang trực ca trùng giờ sự kiện. Chọn nhân viên rảnh bên dưới để xếp ca &amp; gán ngay.</div>';
                } else {
                    onList.innerHTML = onStaff.map(st => {
                        const actionHtml = st.daGanSuKien
                            ? `<span class="badge bg-success-subtle text-success border border-success-subtle rounded-pill px-2.5 py-1"><i class="bi bi-check-circle-fill me-1"></i>Đã gán (${escEv(st.vaiTroDaGan)})</span>`
                            : st.coTheGan
                                ? `<button type="button" class="btn btn-xs btn-success rounded-pill px-3 py-1 fw-bold" onclick="submitQuickEventStaff(${st.maNhanVien}, ${st.maPhanCa}, null, this)"><i class="bi bi-plus-circle me-1"></i>Gán vào SK</button>`
                                : `<span class="badge bg-light text-muted border rounded-pill px-2 py-1">${escEv(st.lyDo || 'Không khả dụng')}</span>`;

                        return `<div class="d-flex flex-wrap align-items-center justify-content-between gap-2 p-2 rounded-2 border bg-light bg-opacity-50">
                            <div>
                                <div class="fw-bold text-dark" style="font-size: 0.84rem;">${escEv(st.hoTen)} <span class="text-muted fw-normal small">· ${escEv(st.tenChucVu)}</span></div>
                                <div class="text-muted" style="font-size: 0.72rem;"><i class="bi bi-clock text-primary me-1"></i>${escEv(st.tenCa)} (${escEv(st.khungGioCa)}) · Trùng SK: <strong>${escEv(st.overlapLabel)}</strong></div>
                            </div>
                            <div>${actionHtml}</div>
                        </div>`;
                    }).join('');
                }

                // Render Free Staff
                const freeStaff = data.freeStaff || [];
                document.getElementById('quickEvFreeCount').textContent = freeStaff.length + ' người';
                if (freeStaff.length === 0) {
                    freeList.innerHTML = '<div class="text-center py-2.5 text-muted small">Không còn nhân sự rảnh nào của bộ phận trong ngày này.</div>';
                } else {
                    freeList.innerHTML = freeStaff.map(st => {
                        const actionHtml = st.coTheXep && quickEvState.suggestedMaCa
                            ? `<button type="button" class="btn btn-xs btn-primary rounded-pill px-3 py-1 fw-bold" onclick="submitQuickEventStaff(${st.maNhanVien}, null, ${quickEvState.suggestedMaCa}, this)"><i class="bi bi-lightning-charge-fill me-1"></i>Xếp ca &amp; Gán SK</button>`
                            : `<span class="badge bg-light text-muted border rounded-pill px-2 py-1">${escEv(st.lyDo || 'Không thể xếp ca')}</span>`;

                        return `<div class="d-flex flex-wrap align-items-center justify-content-between gap-2 p-2 rounded-2 border bg-white">
                            <div>
                                <div class="fw-bold text-dark" style="font-size: 0.84rem;">${escEv(st.hoTen)} <span class="text-muted fw-normal small">· ${escEv(st.tenChucVu)}</span></div>
                                <div class="text-muted" style="font-size: 0.72rem;">Chưa có ca ngày ${escEv(sk.ngayHienThi)}</div>
                            </div>
                            <div>${actionHtml}</div>
                        </div>`;
                    }).join('');
                }
            } catch (err) {
                console.error(err);
                if (onList) onList.innerHTML = '<div class="alert alert-danger mb-0 small">Lỗi kết nối máy chủ khi tải danh sách nhân sự.</div>';
            }
        }

        window.submitQuickEventStaff = async function (maNhanVien, maPhanCa, maCa, btnEl) {
            const roleSel = document.getElementById('quickEvRoleSelect');
            const vaiTro = roleSel ? roleSel.value : '';
            const alertBox = document.getElementById('quickEvAlertBox');
            if (!vaiTro) {
                if (alertBox) {
                    alertBox.className = 'alert alert-warning py-2 px-3 small mb-2';
                    alertBox.textContent = 'Vui lòng chọn vai trò sự kiện trước khi gán.';
                }
                return;
            }

            const origHtml = btnEl ? btnEl.innerHTML : '';
            if (btnEl) { btnEl.disabled = true; btnEl.innerHTML = '<span class="spinner-border spinner-border-sm"></span>'; }

            try {
                const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
                const res = await fetch('/PhanCa/QuickAssignEventStaffAjax', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'RequestVerificationToken': token
                    },
                    body: JSON.stringify({
                        maDuAn: quickEvState.maDuAn,
                        maNhanVien: maNhanVien,
                        maPhanCa: maPhanCa,
                        maCa: maCa,
                        vaiTro: vaiTro
                    })
                });
                const data = await res.json();
                if (data && data.success) {
                    quickEvState.dirty = true;
                    if (alertBox) {
                        alertBox.className = 'alert alert-success py-2 px-3 small mb-2';
                        alertBox.innerHTML = `<i class="bi bi-check-circle-fill me-1"></i>${escEv(data.message)}`;
                    }
                    await reloadQuickEventStaffData();
                } else {
                    if (alertBox) {
                        alertBox.className = 'alert alert-danger py-2 px-3 small mb-2';
                        alertBox.innerHTML = `<i class="bi bi-exclamation-triangle-fill me-1"></i>${escEv(data?.message || 'Không thể gán nhân sự.')}`;
                    }
                    if (btnEl) { btnEl.disabled = false; btnEl.innerHTML = origHtml; }
                }
            } catch (err) {
                if (alertBox) {
                    alertBox.className = 'alert alert-danger py-2 px-3 small mb-2';
                    alertBox.textContent = 'Lỗi kết nối khi gán nhân sự sự kiện.';
                }
                if (btnEl) { btnEl.disabled = false; btnEl.innerHTML = origHtml; }
            }
        };

        window.handleEventDemandAddShift = function (modalId, deptId, dateStr, roleName, eventTitle, deptName) {
            const modalEl = document.getElementById(modalId);
            if (modalEl) {
                const inst = bootstrap.Modal.getInstance(modalEl);
                if (inst) inst.hide();
            }
            setTimeout(function () {
                if (typeof openCreateShiftForEventDemand === 'function') {
                    openCreateShiftForEventDemand(deptId, dateStr, roleName, eventTitle, deptName);
                }
            }, 250);
        };
    })();

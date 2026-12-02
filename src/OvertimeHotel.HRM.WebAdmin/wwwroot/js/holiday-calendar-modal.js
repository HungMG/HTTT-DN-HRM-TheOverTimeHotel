(function () {
  'use strict';

  var modalEl = document.getElementById('holidayCalendarModal');
  if (!modalEl) return;

  var canManage = modalEl.getAttribute('data-can-manage') === 'true';
  var yearInput = document.getElementById('holidayYearInput');
  var prevBtn = document.getElementById('holidayPrevYearBtn');
  var nextBtn = document.getElementById('holidayNextYearBtn');
  var countBadge = document.getElementById('holidayCountBadge');
  var tableBody = document.getElementById('holidayTableBody');
  var alertBox = document.getElementById('holidayModalAlert');
  var syncBtn = document.getElementById('holidaySyncYearBtn');
  var newCompBtn = document.getElementById('holidayNewCompBtn');
  var editorCard = document.getElementById('holidayEditorCard');
  var editorTitle = document.getElementById('holidayEditorTitle');
  var closeEditorBtn = document.getElementById('holidayCloseEditorBtn');
  var cancelEditorBtn = document.getElementById('holidayCancelEditorBtn');
  var form = document.getElementById('holidayOverrideForm');

  var holDate = document.getElementById('holDate');
  var holName = document.getElementById('holName');
  var holType = document.getElementById('holType');
  var holScope = document.getElementById('holScope');
  var holSystem = document.getElementById('holSystem');
  var holPayroll = document.getElementById('holPayroll');
  var holActive = document.getElementById('holActive');
  var holNote = document.getElementById('holNote');

  var currentItems = [];
  var hasMutated = false;

  function getAntiForgeryToken() {
    var input = form ? form.querySelector('input[name="__RequestVerificationToken"]') : null;
    if (input && input.value) return input.value;
    var anyToken = document.querySelector('input[name="__RequestVerificationToken"]');
    return anyToken ? anyToken.value : '';
  }

  function showAlert(message, type) {
    if (!alertBox) return;
    alertBox.textContent = message;
    alertBox.className = 'alert py-2 px-3 small mb-3 alert-' + (type || 'info');
  }

  function hideAlert() {
    if (!alertBox) return;
    alertBox.className = 'alert d-none py-2 px-3 small mb-3';
  }

  function escapeHtml(text) {
    var div = document.createElement('div');
    div.textContent = text == null ? '' : String(text);
    return div.innerHTML;
  }

  function loadYear(year) {
    var y = Math.min(2100, Math.max(1900, parseInt(year, 10) || new Date().getFullYear()));
    if (yearInput) yearInput.value = y;
    if (tableBody) {
      tableBody.innerHTML = '<tr><td colspan="' + (canManage ? 8 : 7) + '" class="text-center text-muted py-4">Đang tải lịch ngày lễ năm ' + y + '...</td></tr>';
    }

    fetch('/LichNgayLe/Year?year=' + encodeURIComponent(y), { headers: { 'X-Requested-With': 'XMLHttpRequest' } })
      .then(function (r) { return r.json(); })
      .then(function (data) {
        currentItems = data.items || [];
        renderTable(currentItems, y);
      })
      .catch(function () {
        if (tableBody) {
          tableBody.innerHTML = '<tr><td colspan="' + (canManage ? 8 : 7) + '" class="text-center text-danger py-4">Không thể tải danh sách ngày lễ.</td></tr>';
        }
      });
  }

  function renderTable(items, year) {
    var activeCount = items.filter(function (x) { return x.dangHieuLuc; }).length;
    if (countBadge) {
      countBadge.textContent = activeCount + ' ngày hiệu lực · năm ' + year;
    }

    if (!items.length) {
      tableBody.innerHTML = '<tr><td colspan="' + (canManage ? 8 : 7) + '" class="text-center text-muted py-4">Chưa có ngày lễ nào trong năm ' + year + '.</td></tr>';
      return;
    }

    var html = '';
    items.forEach(function (item) {
      var isComp = item.loaiNgay === 'NGHI_BU_LE';
      var isAdminOnly = item.phamViApDung === 'HANH_CHINH';
      var rowClass = item.dangHieuLuc ? '' : 'table-secondary text-muted opacity-75';

      var typeBadge = isComp
        ? '<span class="badge bg-warning-subtle text-warning-emphasis border border-warning-subtle">Nghỉ bù lễ</span>'
        : '<span class="badge bg-danger-subtle text-danger border border-danger-subtle">Lễ chính thức</span>';

      var scopeBadge = isAdminOnly
        ? '<span class="badge bg-info-subtle text-info-emphasis border border-info-subtle">Khối Hành chính</span>'
        : '<span class="badge bg-primary-subtle text-primary-emphasis border border-primary-subtle">Toàn khách sạn</span>';

      var payrollBadge = item.apDungHeSoLe && item.dangHieuLuc
        ? '<span class="badge text-bg-success">300%</span>'
        : '<span class="badge text-bg-light border text-muted">Không</span>';

      var statusBadge = !item.dangHieuLuc
        ? '<span class="badge text-bg-secondary">Đã tắt</span>'
        : (item.laTuyChinh
          ? '<span class="badge bg-primary-subtle text-primary border border-primary-subtle">Tùy chỉnh</span>'
          : '<span class="badge bg-light text-secondary border">Tự động</span>');

      html += '<tr class="' + rowClass + '">';
      html += '<td><div class="fw-bold">' + escapeHtml(item.ngayHienThi) + '</div><div class="text-muted" style="font-size:0.72rem;">' + escapeHtml(item.thu) + '</div></td>';
      html += '<td><span class="fw-semibold text-secondary">' + escapeHtml(item.amLich) + '</span></td>';
      html += '<td><div class="fw-semibold">' + escapeHtml(item.tenNgayLe) + '</div>' +
              (item.ghiChu ? '<div class="text-muted" style="font-size:0.74rem;">' + escapeHtml(item.ghiChu) + '</div>' : '') + '</td>';
      html += '<td>' + typeBadge + '</td>';
      html += '<td>' + scopeBadge + '</td>';
      html += '<td class="text-center">' + payrollBadge + '</td>';
      html += '<td class="text-center">' + statusBadge + '</td>';

      if (canManage) {
        html += '<td class="text-end text-nowrap">';
        html += '<button type="button" class="btn btn-xs btn-outline-primary py-0 px-2 me-1" data-hol-edit="' + escapeHtml(item.ngay) + '" title="Chỉnh sửa"><i class="bi bi-pencil"></i></button>';
        if (item.laTuyChinh || !item.dangHieuLuc) {
          html += '<button type="button" class="btn btn-xs btn-outline-secondary py-0 px-2" data-hol-reset="' + escapeHtml(item.ngay) + '" title="Khôi phục mặc định tự động"><i class="bi bi-arrow-counterclockwise"></i></button>';
        }
        html += '</td>';
      }

      html += '</tr>';
    });

    tableBody.innerHTML = html;
  }

  function openEditor(item, prefillDate) {
    if (!canManage || !editorCard) return;
    hideAlert();
    editorCard.classList.remove('d-none');

    if (item) {
      editorTitle.textContent = 'Điều chỉnh ngày lễ: ' + item.ngayHienThi;
      holDate.value = item.ngay;
      holName.value = item.tenNgayLe;
      holType.value = item.loaiNgay;
      holScope.value = item.phamViApDung;
      holSystem.value = item.heLich;
      holPayroll.checked = !!item.apDungHeSoLe;
      holActive.checked = !!item.dangHieuLuc;
      holNote.value = item.ghiChu || '';
    } else {
      editorTitle.textContent = 'Thêm ngày lễ / ngày nghỉ bù mới';
      var y = yearInput ? yearInput.value : new Date().getFullYear();
      holDate.value = prefillDate || (y + '-05-02');
      holName.value = '';
      holType.value = 'NGHI_BU_LE';
      holScope.value = 'HANH_CHINH';
      holSystem.value = 'NGHI_BU';
      holPayroll.checked = true;
      holActive.checked = true;
      holNote.value = 'Chỉ áp dụng cho khối Ca Hành chính; khối đi ca 24/7 làm việc bình thường.';
    }

    editorCard.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  }

  function closeEditor() {
    if (editorCard) editorCard.classList.add('d-none');
  }

  // Tự động gợi ý phạm vi khi đổi loại ngày: Nghỉ bù -> Hành chính, Lễ chính thức -> Toàn khách sạn
  if (holType && holScope && holSystem) {
    holType.addEventListener('change', function () {
      if (holType.value === 'NGHI_BU_LE') {
        holScope.value = 'HANH_CHINH';
        holSystem.value = 'NGHI_BU';
      } else {
        holScope.value = 'TOAN_CONG_TY';
        if (holSystem.value === 'NGHI_BU') holSystem.value = 'DUONG_LICH';
      }
    });
  }

  if (prevBtn) prevBtn.addEventListener('click', function () { loadYear((parseInt(yearInput.value, 10) || 2026) - 1); });
  if (nextBtn) nextBtn.addEventListener('click', function () { loadYear((parseInt(yearInput.value, 10) || 2026) + 1); });
  if (yearInput) yearInput.addEventListener('change', function () { loadYear(yearInput.value); });
  if (newCompBtn) newCompBtn.addEventListener('click', function () { openEditor(null); });
  if (closeEditorBtn) closeEditorBtn.addEventListener('click', closeEditor);
  if (cancelEditorBtn) cancelEditorBtn.addEventListener('click', closeEditor);

  if (tableBody) {
    tableBody.addEventListener('click', function (e) {
      var editBtn = e.target.closest('[data-hol-edit]');
      if (editBtn) {
        var dateKey = editBtn.getAttribute('data-hol-edit');
        var found = currentItems.find(function (x) { return x.ngay === dateKey; });
        openEditor(found, dateKey);
        return;
      }

      var resetBtn = e.target.closest('[data-hol-reset]');
      if (resetBtn) {
        var resetDate = resetBtn.getAttribute('data-hol-reset');
        fetch('/LichNgayLe/Reset', {
          method: 'POST',
          headers: {
            'Content-Type': 'application/json',
            'RequestVerificationToken': getAntiForgeryToken()
          },
          body: JSON.stringify({ ngay: resetDate })
        })
          .then(function (r) { return r.json(); })
          .then(function (res) {
            showAlert(res.message || 'Đã khôi phục mặc định.', res.success ? 'success' : 'danger');
            if (res.success) {
              hasMutated = true;
              loadYear(yearInput.value);
            }
          });
      }
    });
  }

  if (form) {
    form.addEventListener('submit', function (e) {
      e.preventDefault();
      var payload = {
        ngay: holDate.value,
        tenNgayLe: holName.value.trim(),
        loaiNgay: holType.value,
        phamViApDung: holScope.value,
        heLich: holSystem.value,
        apDungHeSoLe: holPayroll.checked,
        dangHieuLuc: holActive.checked,
        ghiChu: holNote.value.trim()
      };

      fetch('/LichNgayLe/Save', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'RequestVerificationToken': getAntiForgeryToken()
        },
        body: JSON.stringify(payload)
      })
        .then(function (r) { return r.json(); })
        .then(function (res) {
          showAlert(res.message || 'Đã lưu.', res.success ? 'success' : 'danger');
          if (res.success) {
            hasMutated = true;
            closeEditor();
            var savedYear = parseInt((payload.ngay || '').split('-')[0], 10);
            loadYear(savedYear || yearInput.value);
          }
        })
        .catch(function () {
          showAlert('Không thể lưu cấu hình ngày lễ. Vui lòng thử lại.', 'danger');
        });
    });
  }

  if (syncBtn) {
    syncBtn.addEventListener('click', function () {
      var y = parseInt(yearInput.value, 10) || new Date().getFullYear();
      syncBtn.disabled = true;
      fetch('/LichNgayLe/SyncYear', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'RequestVerificationToken': getAntiForgeryToken()
        },
        body: JSON.stringify({ year: y })
      })
        .then(function (r) { return r.json(); })
        .then(function (res) {
          showAlert(res.message || 'Đã đồng bộ.', res.success ? 'success' : 'danger');
          if (res.success) {
            hasMutated = true;
            loadYear(y);
          }
        })
        .finally(function () { syncBtn.disabled = false; });
    });
  }

  modalEl.addEventListener('show.bs.modal', function () {
    hideAlert();
    closeEditor();
    hasMutated = false;
    var y = parseInt(modalEl.getAttribute('data-initial-year'), 10) || new Date().getFullYear();
    if (window.phancaCalendarData && window.phancaCalendarData.year) {
      y = window.phancaCalendarData.year;
    }
    loadYear(y);
  });

  modalEl.addEventListener('hidden.bs.modal', function () {
    if (hasMutated) {
      window.location.reload();
    }
  });

  window.openHolidayCalendarModal = function (year, prefillDate) {
    if (year) modalEl.setAttribute('data-initial-year', String(year));
    var bsModal = bootstrap.Modal.getOrCreateInstance(modalEl);
    bsModal.show();
    if (prefillDate && canManage) {
      setTimeout(function () {
        var found = currentItems.find(function (x) { return x.ngay === prefillDate; });
        openEditor(found || null, prefillDate);
      }, 280);
    }
  };
})();

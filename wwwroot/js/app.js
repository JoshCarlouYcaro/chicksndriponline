(function () {
    'use strict';

    // Mobile admin menu.
    var toggle = document.getElementById('menuToggle');
    var sidebar = document.getElementById('sidebar');
    if (toggle && sidebar) {
        toggle.addEventListener('click', function () {
            var open = sidebar.classList.toggle('open');
            toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
        });
    }

    // Label every table cell with its column heading so tables become readable cards on phones.
    Array.prototype.forEach.call(document.querySelectorAll('table.table'), function (table) {
        var heads = Array.prototype.map.call(table.querySelectorAll('thead th'), function (th) { return th.textContent.trim(); });
        Array.prototype.forEach.call(table.querySelectorAll('tbody tr, tfoot tr'), function (tr) {
            var col = 0;
            Array.prototype.forEach.call(tr.children, function (td) {
                var label = heads[col];
                if (label) td.setAttribute('data-label', label);
                col += td.colSpan || 1;
            });
        });
    });
})();

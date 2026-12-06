(()=>{
'use strict';
const table=document.getElementById('recordsTable');if(!table)return;
const rows=Array.from(table.querySelectorAll('tbody tr'));
const search=document.getElementById('tableSearch');
const filter=document.getElementById('tableStatus');
const driverFilter = document.getElementById('filterDriver');
const passengerFilter = document.getElementById('filterPassenger');
const size=document.getElementById('tablePageSize');
const pager=document.getElementById('tablePager');
const summary=document.getElementById('tableSummary');
const indicator=document.getElementById('pageIndicator');
const empty=document.getElementById('filterEmpty');
const prev=document.getElementById('pagePrevious');const next=document.getElementById('pageNext');
const statusChoices=Array.from(new Set(rows.map(r=>r.dataset.status||'').filter(x=>x&&/^(Active|Pending|Approved|Rejected|Scheduled|Requested|Confirmed|Boarded|Completed|Cancelled|Open|Matched|Returned|Closed|Paid|Void|Inactive|Suspended)$/i.test(x)))).sort();
if(statusChoices.length===0){filter.style.display='none';}
for(const status of statusChoices){const opt=document.createElement('option');opt.value=status;opt.textContent=status;filter.append(opt);}
let page=1;let sortColumn=-1;let sortAscending=true;
function naturalCompare(a,b){const val=x=>{const normalized=x.trim().replace(/^RM\s*/i,'').replace(/[, ]/g,'');return normalized!==''&&!isNaN(Number(normalized))?Number(normalized):null;};const an=val(a),bn=val(b);return an!==null&&bn!==null?an-bn:a.localeCompare(b,undefined,{numeric:true,sensitivity:'base'});}
function draw() {
    const q = (search.value || '').trim().toLocaleLowerCase();
    const status = filter.value;

    const selectedDriver = driverFilter
        ? driverFilter.value
        : '';

    const selectedPassenger = passengerFilter
        ? passengerFilter.value
        : '';

    let matches = rows.filter(row =>
        (!q || row.textContent.toLocaleLowerCase().includes(q)) &&
        (!status || row.dataset.status === status) &&
        (!selectedDriver || row.dataset.driver === selectedDriver) &&
        (!selectedPassenger || row.dataset.passenger === selectedPassenger)
    );
 if(sortColumn>=0){matches.sort((a,b)=>{const av=a.cells[sortColumn]?.innerText||'',bv=b.cells[sortColumn]?.innerText||'';return naturalCompare(av,bv)*(sortAscending?1:-1);});}
 const limit=Number(size.value)||10;const maxPage=Math.max(1,Math.ceil(matches.length/limit));page=Math.min(page,maxPage);
 for(const row of rows)row.hidden=true;
 const visibleRows = document.createDocumentFragment();
 for (const row of matches.slice((page-1)*limit, page*limit)) {
     row.hidden = false;
     visibleRows.appendChild(row);
 }
 table.tBodies[0].appendChild(visibleRows);
 summary.textContent=`Showing ${matches.length?((page-1)*limit+1):0}-${Math.min(page*limit,matches.length)} of ${matches.length} matching records (${rows.length} total)`;
 indicator.textContent=`Page ${page} of ${maxPage}`;prev.disabled=page===1;next.disabled=page===maxPage;
 empty.hidden=matches.length!==0||rows.length===0;pager.hidden=rows.length===0;
}
search.addEventListener('input', () => {
    page = 1;
    draw();
});

filter.addEventListener('change', () => {
    page = 1;
    draw();
});

if (driverFilter) {
    driverFilter.addEventListener('change', () => {
        page = 1;
        draw();
    });
}

if (passengerFilter) {
    passengerFilter.addEventListener('change', () => {
        page = 1;
        draw();
    });
}

size.addEventListener('change', () => {
    page = 1;
    draw();
});
prev.addEventListener('click',()=>{if(page>1){page--;draw()}});
next.addEventListener('click',()=>{page++;draw()});
document.getElementById('clearTableFilters').addEventListener('click', () => {
    search.value = '';
    filter.value = '';

    if (driverFilter) {
        driverFilter.value = '';
    }

    if (passengerFilter) {
        passengerFilter.value = '';
    }

    size.value = '10';
    page = 1;
    sortColumn = -1;
    sortAscending = true;

    document.querySelectorAll('[data-sort-col] span')
        .forEach(x => x.textContent = '↕');

    draw();
});
for(const button of document.querySelectorAll('[data-sort-col]'))button.addEventListener('click',()=>{const col=Number(button.dataset.sortCol);if(col===sortColumn)sortAscending=!sortAscending;else{sortColumn=col;sortAscending=true;}
 document.querySelectorAll('[data-sort-col] span').forEach(x=>x.textContent='↕');button.querySelector('span').textContent=sortAscending?'↑':'↓';page=1;draw();});
draw();
})();

// Each section loads a new page. Reveal its tab without moving the page
// away from a linked chapter or stealing focus from a form.
const tabs = document.querySelector(".book-review-tabs");
const current = tabs?.querySelector('[aria-current="page"]');
if (current) {
    new ResizeObserver(() => {
        if (tabs.scrollWidth > tabs.clientWidth) {
            tabs.scrollLeft = current.offsetLeft + (current.offsetWidth - tabs.clientWidth) / 2;
        }
    }).observe(tabs);
}

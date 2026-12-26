(() => {
    const search=document.getElementById("dashboard-module-search");
    if(!search)return;
    const groups=[...document.querySelectorAll("[data-module-group]")];
    const empty=document.getElementById("dashboard-modules-empty");
    function filter(){
        const term=search.value.trim().toLocaleLowerCase();
        let visible=0;
        for(const group of groups){
            const groupMatch=group.dataset.moduleGroup.toLocaleLowerCase().includes(term);
            const links=[...group.querySelectorAll(".dashboard-module-links a")];
            for(const link of links)link.hidden=!groupMatch && !link.textContent.toLocaleLowerCase().includes(term);
            group.hidden=links.every(link=>link.hidden);
            if(!group.hidden)visible++;
        }
        empty.hidden=visible>0;
    }
    search.addEventListener("input",filter);
    document.querySelectorAll(".dashboard-tile").forEach(link=>link.addEventListener("click",()=>{
        search.value="";filter();
    }));
})();

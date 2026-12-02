<script lang="ts">
  import { affected, type VersionNotice } from '../lib/share-version'
  import Icon from './Icon.svelte'

  // 跨游戏版本的阵容（431）：照常导入，这里说清是哪个版本搭的、阵容里哪些干员和盟约在新版本变了。
  // 导入面板和广场详情共用；post 为 true 时是广场帖子的口吻
  let { notice, post = false }: { notice: VersionNotice; post?: boolean } = $props()
  let open = $state(false)
  const any = $derived(affected(notice))
  const covs = (list: string[]) => list.join(' · ') || '无'
</script>

<div class="vn">
  <div class="hd">
    <span class="ver">旧版本 · {notice.from}</span>
    <span class="now">当前 {notice.to}</span>
  </div>
  <p>
    {post ? '这套阵容' : '这个分享码'}是按 {notice.from} 的数据搭的，{post ? '照常能导入' : '导入后内容不变'}。
    {any ? `下面这些在 ${notice.to} 有改动，建议对照新版本核对。` : '阵容里的干员和目标盟约在新版本没有改动。'}
  </p>
  {#if any}
    <dl>
      {#if notice.removed.length}<dt>已出池</dt><dd>{notice.removed.join('、')}</dd>{/if}
      {#if notice.effect.length}
        <dt>效果改了</dt>
        <dd>
          {notice.effect.map((x) => x.name).join('、')}
          <button class="lnk" onclick={() => (open = !open)}>{open ? '收起' : '看改动'}<Icon name={open ? 'arrowUp' : 'arrowDown'} size={11} /></button>
        </dd>
        {#if open}
          <dd class="diff">
            {#each notice.effect as x (x.name)}
              <div><b>{x.name}</b><s>{x.from}</s><span>{x.to}</span></div>
            {/each}
          </dd>
        {/if}
      {/if}
      {#if notice.covenant.length}
        <dt>盟约变了</dt>
        <dd>
          {#each notice.covenant as x (x.name)}
            <div>{x.name}<span class="dim">{covs(x.from)}</span><span class="arr">→</span>{covs(x.to)}</div>
          {/each}
        </dd>
      {/if}
      {#if notice.covenants.length}<dt>盟约数值</dt><dd>{notice.covenants.map((x) => x.name).join('、')}</dd>{/if}
    </dl>
  {/if}
</div>

<style>
  .vn {
    display: grid;
    gap: 6px;
    padding: 8px 10px;
    font-size: var(--fs-base);
    line-height: 1.5;
    color: var(--fg-2);
    background: rgb(var(--gold-rgb) / 0.08);
    box-shadow: inset var(--edge) 0 0 var(--gold);
  }
  .hd {
    display: flex;
    align-items: center;
    gap: 8px;
  }
  .ver {
    padding: 0 5px;
    font-size: var(--fs-xs);
    font-weight: var(--fw-bold);
    color: var(--gold-ink);
    background: var(--gold);
  }
  .now {
    font-size: var(--fs-sm);
    color: var(--fg-4);
  }
  p {
    margin: 0;
  }
  dl {
    display: grid;
    grid-template-columns: auto 1fr;
    gap: 4px 10px;
    margin: 0;
  }
  dt {
    color: var(--gold);
    white-space: nowrap;
  }
  dd {
    margin: 0;
    min-width: 0;
    color: var(--fg-1);
  }
  .dim {
    margin-left: 6px;
    color: var(--fg-4);
  }
  .arr {
    margin: 0 4px;
    color: var(--fg-4);
  }
  .lnk {
    display: inline-flex;
    align-items: center;
    gap: 2px;
    margin-left: 6px;
    font-size: var(--fs-sm);
    color: var(--fg-3);
  }
  .lnk:hover {
    color: var(--gold);
  }
  .diff {
    grid-column: 1 / -1;
    display: grid;
    gap: 6px;
    max-height: 180px;
    overflow-y: auto;
    padding: 6px 8px;
    font-size: var(--fs-sm);
    background: var(--well);
  }
  .diff div {
    display: grid;
    gap: 1px;
  }
  .diff s {
    color: var(--fg-4);
  }
</style>

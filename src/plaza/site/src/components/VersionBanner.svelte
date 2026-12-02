<script lang="ts">
  import { affected, type VersionNotice } from '../../../../ui/src/lib/share-version'
  import { cov } from '../data'
  import OpAvatar from './OpAvatar.svelte'

  // 旧游戏版本的帖子（431）：照常能导入，说清是按哪个版本搭的、阵容里哪些干员和盟约在新版本变了
  let { notice }: { notice: VersionNotice } = $props()
  const any = $derived(affected(notice))
  const names = (ids: string[]) => ids.join(' · ') || '无'
</script>

<div class="vb">
  <div class="hd">
    <span class="ver">旧版本 · {notice.from}</span>
    <span class="now">当前 {notice.to}</span>
  </div>
  <p>
    这套阵容是按 {notice.from} 的数据搭的，照常能导入。{any ? `下面这些在 ${notice.to} 有改动，建议对照新版本核对。` : '阵容里的干员和目标盟约在新版本没有改动。'}
  </p>
  {#if any}
    <dl>
      {#if notice.removed.length}
        <dt>已出池</dt>
        <dd class="ops">{#each notice.removed as n (n)}<OpAvatar name={n} size={34} showName />{/each}</dd>
      {/if}
      {#if notice.effect.length}
        <dt>效果改了</dt>
        <dd class="list">
          {#each notice.effect as x (x.name)}
            <div class="row"><OpAvatar name={x.name} size={34} /><div><b>{x.name}</b><s>{x.from}</s><span>{x.to}</span></div></div>
          {/each}
        </dd>
      {/if}
      {#if notice.covenant.length}
        <dt>盟约变了</dt>
        <dd class="list">
          {#each notice.covenant as x (x.name)}
            <div class="row"><OpAvatar name={x.name} size={34} /><div><b>{x.name}</b><span><i>{names(x.from)} →</i> {names(x.to)}</span></div></div>
          {/each}
        </dd>
      {/if}
      {#if notice.covenants.length}
        <dt>盟约数值</dt>
        <dd>{notice.covenants.map((x) => cov(x.id).name).join('、')}</dd>
      {/if}
    </dl>
  {/if}
</div>

<style>
  .vb {
    display: grid;
    gap: 8px;
    margin-bottom: 14px;
    padding: 12px 14px;
    line-height: 1.6;
    color: var(--fg-2);
    background: rgb(var(--gold-rgb) / 0.08);
    box-shadow: inset 2px 0 0 var(--gold);
  }
  .hd {
    display: flex;
    align-items: center;
    gap: 10px;
  }
  .ver {
    padding: 0 6px;
    font-size: 12px;
    font-weight: var(--fw-bold);
    color: var(--gold-ink);
    background: var(--gold);
  }
  .now {
    font-size: 13px;
    color: var(--fg-4);
  }
  p {
    margin: 0;
  }
  dl {
    display: grid;
    grid-template-columns: auto 1fr;
    gap: 8px 14px;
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
  .ops {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
  }
  .list {
    display: grid;
    gap: 8px;
  }
  .row {
    display: flex;
    align-items: flex-start;
    gap: 10px;
  }
  .row > div {
    display: grid;
    min-width: 0;
    font-size: 13px;
  }
  .row s,
  .row i {
    font-style: normal;
    color: var(--fg-4);
  }
  @media (max-width: 560px) {
    dl {
      grid-template-columns: 1fr;
      gap: 4px;
    }
  }
</style>

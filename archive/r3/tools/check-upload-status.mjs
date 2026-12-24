import { readFileSync } from 'node:fs'
import { runInNewContext } from 'node:vm'
import assert from 'node:assert/strict'

const script = readFileSync(new URL('../server/Platform/wwwroot/js/platform.js',import.meta.url),'utf8')
const start = script.indexOf('    async function upload(')
const end = script.indexOf('    function teamContext()',start)
assert.ok(start >= 0 && end > start, 'locate active upload routine')
let resets = 0, notifications = 0, uploads = 0, refreshes = 0
let submitError = false, listError = true
const uploadState = { textContent:'' }
const form = { dataset:{upload:'package'}, reset(){resets++} }
const file = new File(['valid dummy'],'ai.zip')
const upload = runInNewContext(script.slice(start,end)+'\nupload', {
  File, FormData: class { get(){return file} },
  $: () => uploadState, shortId: id => id.slice(0,8), statuses:{},
  async api(route) {
    assert.equal(route,'/api/submission-packages')
    uploads++
    if (submitError) throw new Error('submit failed')
    return {id:'a1b2c3d4a5b6c7d8', name:'Test version', status:'queued'}
  },
  async loadVersions() {refreshes++; if(listError) throw new Error('list unavailable')},
  notify(){notifications++},
})
await upload(form)
assert.equal(uploads,1)
assert.equal(refreshes,1)
assert.equal(resets,1)
assert.equal(notifications,1)
assert.match(uploadState.textContent,/已提交.*a1b2c3d4.*无需重新上传/)
submitError = true; listError = false
await assert.rejects(upload(form),/submit failed/)
assert.equal(resets,1)
assert.equal(refreshes,1)
assert.match(uploadState.textContent,/未确认提交结果.*刷新版本列表/)
console.log('PASS: Accepted ZIP remains successful when refresh fails; unconfirmed upload stays distinct.')

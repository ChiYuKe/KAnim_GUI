// Run with node from the solution directory after a Release build.
import { spawn } from 'node:child_process'
import { createInterface } from 'node:readline'
import { once } from 'node:events'
import { mkdtempSync, mkdirSync, writeFileSync, readdirSync, existsSync, realpathSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve, dirname } from 'node:path'
import assert from 'node:assert/strict'

const exe = resolve(process.argv[2] || 'KAnimGui.Mcp/bin/Release/net8.0-windows/KAnimGui.Mcp.exe')
const studio = exe.endsWith('KAnimStudio.exe')
const home = studio ? dirname(exe) : mkdtempSync(join(tmpdir(), 'kanim-animation-'))
const input = join(home, 'Workspace', 'Input')
mkdirSync(input, {recursive: true})
const pngPath = join(mkdtempSync(join(input, 'test-')), 'dot_0.png')
writeFileSync(pngPath, Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=', 'base64'))
const proc = spawn(exe, studio ? ['--mcp-server'] : [], {timeout: 30000, env: {...process.env,
  KANIM_MCP_HOME: home, KANIM_MCP_ALLOWED_ROOTS: join(home, 'Workspace')}})
const ended = once(proc, 'exit')
proc.stderr.on('data', chunk => { if (process.env.MCP_TEST_VERBOSE) process.stderr.write(chunk) })
const lines = createInterface({ input: proc.stdout })[Symbol.asyncIterator]()
let id = 0
async function rpc(method, params, notice = false) {
  proc.stdin.write(JSON.stringify({jsonrpc:'2.0',id:notice ? undefined : ++id,method,params})+'\n')
  if (notice) return
  const line = await lines.next()
  assert.ok(!line.done, 'MCP server stopped')
  const msg = JSON.parse(line.value)
  assert.equal(msg.id, id)
  assert.ok(!msg.error, JSON.stringify(msg.error))
  return msg.result
}
async function call(name, args = {}, error = false) {
  const result = await rpc('tools/call', {name,arguments:args})
  assert.equal(!!result.isError, error, name+' '+JSON.stringify(result.content).slice(0,500))
  return result.structuredContent
}
try {
  const init = await rpc('initialize', {protocolVersion:'2025-06-18',clientInfo:{name:'animation-test',version:'1'},capabilities:{}})
  assert.match(init.instructions,/search_local_assets/)
  await rpc('notifications/initialized', {}, true)
  const tools = (await rpc('tools/list', {})).tools
  console.log(tools.map(t => t.name).join(' '))
  const templates = await call('list_animation_templates')
  assert.ok(templates.items.some(t => t.name === '动物模板'))
  const templateMotions = await call('list_template_animations',{template:'动物模板',limit:4})
  assert.ok(templateMotions.totalMatches >= 4)
  await call('create_animation_project',{name:'actor-test',frames:8,fps:25})
  const template = {template:'复制人基础模板',motion:'anim_idles_default|idle_default'}
  const actor = await call('insert_template_actor',{...template,actorId:'A',x:-42})
  assert.ok(actor.layers.length && actor.markers.length)
  await call('insert_template_actor',{...template,actorId:'B',x:42,mirrored:true,mode:'editable'})
  await call('insert_template_actor',{...template,actorId:'A'},true)
  const arm = actor.layers.find(l=>l.drawOrder>=0).layer
  await call('set_sprite_anchors',{edits:[{layer:arm,anchors:[{name:'mount',x:0,y:0}]}]})
  const pose = await call('inspect_actor_pose',{layers:[arm],frames:[0,7]})
  assert.equal(pose.frames[0].layers[0].anchors[0].source,'manual')
  assert.equal(pose.frames[0].layers[0].reference.originalMatrix.length,6)
  const missing = await call('validate_actor_connections',{pairs:[{parentLayer:arm,parentAnchor:'mount',childLayer:arm,mountAnchor:'missing'}]})
  assert.equal(missing.uncalibrated,8)
  const options = {frames:[0,7],cameraY:-60,cameraSize:240,checkerboard:true,overlayTemplate:true}
  const pair = await call('preview_animation_strip',options)
  assert.equal(pair.crops.length,2)
  const saved = await call('save_animation_project')
  await call('open_animation_project',saved)
  assert.equal((await call('preview_animation_strip',options)).pngBase64,pair.pngBase64)
  const compiled = await call('export_animation')
  assert.ok(compiled.succeeded,JSON.stringify(compiled))
  console.log('Actor round trip OK',actor.layers.length,'tracks',actor.markers.length,'markers',compiled.outputDirectory)
  await call('create_animation_project_from_template',{name:'template-reference',template:'动物模板',referenceOnly:true})
  if (process.env.TEST_ONI_CATALOG) {
    const all = await call('search_local_assets',{limit:1})
    const dupe = await call('search_local_assets',{query:'复制人',type:'KAnim',limit:5})
    const wave = await call('search_local_assets',{query:'复制人挥手',type:'KAnim',limit:5})
    console.log('Catalog',all.totalMatches,'dupe',dupe.totalMatches,'wave',wave.totalMatches,wave.items.map(a=>a.matchedAnimations))
    const {assetId} = wave.items[0] || dupe.items[0]
    const details = await call('get_asset_details',{assetId})
    const symbols = await call('list_sprite_symbols',{assetId})
    const clips = await call('inspect_animation',{assetId})
    const animation = clips.items.find(a=>a.frames>0).name
    const frame = await call('get_animation_frame',{assetId,animation,frame:0})
    const trajectory = await call('get_layer_trajectory',{assetId,animation,layer:String(frame.elements[0].symbolHash)})
    console.log('Metadata',details.width,details.height,symbols.totalMatches,clips.totalMatches,trajectory.totalMatches)
  }
  await call('create_animation_project',{name:'animation-test',frames:12,fps:12,replace:true})
  const assets = await call('search_workspace_assets',{query:pngPath.split(/[\\/]/).at(-2)})
  assert.equal(realpathSync.native(assets.items[0].path),realpathSync.native(pngPath))
  await call('import_sprite',{pngPath:assets.items[0].path})
  await call('add_animation_layer',{sprite:'dot_0'})
  const layer = 'dot_0'
  await call('set_keyframe',{layer,frame:10,angle:180,opacity:20})
  await call('set_interpolation',{layer,frame:0,interpolation:'smooth'})
  await call('set_transform',{layer,frame:5,x:4})
  const inspect = () => call('get_animation_project',{includeKeys:true})
  const keys = (await inspect()).animations[0].layers[0].keys
  assert.equal(keys[1].angle,90)
  assert.equal(keys[1].x,4)
  await call('undo_animation')
  await call('set_animation_timing',{frames:5},true)
  await call('set_animation_timing',{looping:false})
  await call('create_animation_project',{name:'lost'},true)
  await call('create_animation',{name:'spin',frames:6})
  await call('add_animation_layer',{sprite:layer,animation:'spin'})
  await call('add_animation_layer',{sprite:layer,animation:'spin',name:'tip_0'})
  const spin = {animation:'spin'}
  await call('create_character_rig',{...spin,bindings:[{layer:'tip_0',parent:layer,pivotX:-0.25}]})
  await call('set_layer_parent',{...spin,layer,parent:'tip_0'},true)
  await call('set_layer_pivot',{...spin,layer:'tip_0',pivotX:-0.5,pivotY:0})
  const edits = [{layer,frame:5,angle:90},{layer:'tip_0',frame:5,x:1,angle:45}]
  const previous = (await inspect()).revision
  await call('batch_set_keyframes',{...spin,edits:[...edits,{layer,frame:6}]},true)
  assert.equal((await inspect()).revision,previous)
  await call('batch_set_keyframes',{...spin,edits})
  await call('undo_animation')
  assert.ok((await inspect()).animations[1].layers.every(l=>l.keyCount===1))
  await call('batch_set_keyframes',{...spin,edits})
  const strip = await call('preview_animation_strip',{...spin,count:3,size:64})
  assert.equal(strip.width,192)
  assert.equal((await call('validate_animation',spin)).valid,true)
  const preview = await call('preview_animation',{frame:5,size:64})
  assert.ok(preview.pngBase64.startsWith('iVBOR'))
  const {scmlPath} = await call('save_animation_project')
  await call('open_animation_project',{scmlPath})
  const {animations} = await inspect()
  assert.equal(animations.length,2)
  assert.equal(animations[1].layers[0].parent,layer)
  assert.equal(animations[1].layers[0].pivotX,-0.5)
  assert.equal(animations[1].layers[0].keyCount,2)
  assert.equal((await call('preview_animation_strip',{...spin,count:3,size:64})).pngBase64,strip.pngBase64)
  assert.equal(animations[0].looping,false)
  assert.equal(animations[0].layers[0].keys.length,2)
  assert.equal(animations[0].layers[0].keys[0].interpolation,'smooth')
  const result = await call('export_animation')
  assert.ok(result.succeeded,JSON.stringify(result))
  const files = readdirSync(result.outputDirectory)
  for (const suffix of ['.png','_anim.bytes','_build.bytes']) assert.ok(files.some(f => f.endsWith(suffix)), files.join(','))
  assert.ok(existsSync(scmlPath))
  console.log('Animation round trip OK',scmlPath,files)
} finally {
  proc.stdin.end()
  await ended
}

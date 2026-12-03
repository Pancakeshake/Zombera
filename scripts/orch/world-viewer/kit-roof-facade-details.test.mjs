import test from 'node:test';
import assert from 'node:assert/strict';
import { finishFlatRoofs } from './kit-flat-roof-details.mjs';
import { finishFacades } from './kit-facade-details.mjs';

const base=()=>({layout:{},cx:0,cz:0,quads:[],tris:[],parts:[],architecture:{signs:[]},
  envelope:{lo:[-1,0,-5],hi:[5,3.5,1]}});
const up=(mat,y,x,z,u,v)=>({mat,axis:1,sign:1,plane:y*1000,u0:x*1000,v0:z*1000,u1:u*1000,v1:v*1000});
function roof() {
  return {id:'top',eaveY:3,pitchRatio:[0,1],outline:[[0,0],[4,0],[4,2],[2,2],[2,4],[0,4]],
    parapet:{height:.9,edges:'all'}};
}
test('reconstruct an L-shaped missing membrane only where all cells bear on an authored ceiling',()=>{
  const c=base();c.layout.roofs=[roof()];
  c.quads=[up('KitSlot_floor',3.5,0,-2,4,0)];
  assert.equal(finishFlatRoofs(c).restoredRoofs,0);
  c.quads.push(up('KitSlot_floor',3.5,0,-4,2,-2));
  const stats=finishFlatRoofs(c);
  assert.equal(stats.restoredRoofs,1);
  assert.equal(stats.restoredParapets,6);
  assert.ok(Math.abs(c.envelope.hi[1]-4.45)<.00001);
  const area=c.tris.filter(t=>t.mat==='KitSlot_roof').reduce((sum,t)=>{
    const v=t.v;
    return sum+Math.abs((v[3]-v[0])*(v[8]-v[2])-(v[6]-v[0])*(v[5]-v[2]))*.5;
  },0);
  assert.equal(area,12);
});
test('fold a continuous flashing run along the supported interior side of existing parapet panels',()=>{
  const c=base();c.layout.roofs=[roof()];
  c.quads=[up('KitSlot_roof',3,-1,-3,5,-.05)];
  for(const x of [0,2])c.parts.push({kind:'parapet',axis:'x',lo:[x,3,-.05],hi:[x+2,3.9,.05]});
  const stats=finishFlatRoofs(c);
  assert.equal(stats.flashingRuns,1);assert.equal(stats.restoredRoofs,0);
  assert.ok(c.tris.every(t=>[2,5,8].every(i=>t.v[i]<-.05)));
});
test('masonry stool fits below the real aperture and skips a neighbouring door',()=>{
  const c=base();c.layout={spec:'Brick house',levels:[{outline:roof().outline}]};
  const window={kind:'opening',name:'Level0_Walls_Exterior_Window_x_0_1_2_y1',lo:[1,1.5,-.05],hi:[3,2.6,.05]};
  c.parts=[window];
  assert.equal(finishFacades(c).masonrySills,1);
  assert.ok(c.tris.every(t=>t.nearOnly && [1,4,7].every(i=>t.v[i]<1.5)));
  c.parts.push({kind:'opening',name:'door',lo:[.22,.5,-.05],hi:[.99,2.6,.05]});
  assert.equal(finishFacades(c).masonrySills,0);
});

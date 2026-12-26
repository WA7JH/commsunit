// ICS form definitions (FEMA ICS forms). Field keys follow the form's own block numbers.
// t: text, area (multi-line), date, time, dt (date and time), sel, table (cols, rows), check (choices). w: columns of 6.
const FORMDEFS = {
  '201':{name:'Incident Briefing', title:'ICS 201 Incident Briefing', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:3}, {k:'2', l:'Incident Number', w:1}, {k:'3d', l:'3. Date/Time Initiated: Date', t:'date', w:1, n:''}, {k:'3t', l:'Time', t:'time', w:1, n:''},
    {k:'4', l:'Map/Sketch (describe the area, or attach a map: perimeter, control lines, ICP, staging, hazards)', t:'area', rows:5, w:6},
    {k:'5', l:'Situation Summary and Health and Safety Briefing (for briefings or transfer of command)', t:'area', rows:6, w:6},
    {k:'7', l:'Current and Planned Objectives', t:'area', rows:5, w:6},
    {k:'8', l:'Current and Planned Actions, Strategies, and Tactics', t:'table', w:6, rows:6, cols:['Time', 'Actions'], now:0},
    {k:'9', l:'Current Organization', t:'table', w:6, rows:9, cols:['Position', 'Name'], pre:['Incident Commander(s)', 'Liaison Officer', 'Safety Officer', 'Public Information Officer', 'Operations Section Chief', 'Planning Section Chief', 'Logistics Section Chief', 'Finance/Admin Section Chief']},
    {k:'10', l:'Resource Summary', t:'table', w:6, rows:8, cols:['Resource', 'Resource Identifier', 'Date/Time Ordered', 'ETA', 'Arrived (X)', 'Notes (location/assignment/status)']},
    {k:'6n', l:'6. Prepared by: Name', w:2, n:''}, {k:'6p', l:'Position/Title', w:2, n:''}, {k:'6s', l:'Signature', w:1, n:''}, {k:'6dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '202':{name:'Incident Objectives', title:'ICS 202 Incident Objectives', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Objective(s)', t:'area', rows:7, w:6},
    {k:'4', l:'Operational Period Command Emphasis', t:'area', rows:4, w:6},
    {k:'4g', l:'General Situational Awareness', t:'area', rows:3, w:6, n:''},
    {k:'5', l:'Site Safety Plan Required?', t:'check', opts:['Yes', 'No'], w:2}, {k:'5l', l:'Approved Site Safety Plan(s) Located At', w:4, n:''},
    {k:'6', l:'Incident Action Plan (the items checked below are included in this Incident Action Plan)', t:'check', opts:['ICS 203', 'ICS 204', 'ICS 205', 'ICS 205A', 'ICS 206', 'ICS 207', 'ICS 208', 'Map/Chart', 'Weather Forecast/Tides/Currents', 'Other Attachments'], w:6},
    {k:'7n', l:'7. Prepared by (Planning Section Chief): Name', w:2, n:''}, {k:'7s', l:'Signature', w:2, n:''}, {k:'7dt', l:'Date/Time', t:'dt', w:2, n:''},
    {k:'8n', l:'8. Approved by Incident Commander: Name', w:2, n:''}, {k:'8s', l:'Signature', w:2, n:''}, {k:'8dt', l:'Date/Time', t:'dt', w:2, n:''}]},
  '203':{name:'Organization Assignment List', title:'ICS 203 Organization Assignment List', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Incident Commander(s) and Command Staff', t:'table', w:3, rows:5, cols:['Position', 'Name'], pre:['IC/UCs', 'Deputy', 'Safety Officer', 'Public Info. Officer', 'Liaison Officer']},
    {k:'4', l:'Agency/Organization Representatives', t:'table', w:3, rows:5, cols:['Agency/Organization', 'Name']},
    {k:'5', l:'Planning Section', t:'table', w:3, rows:7, cols:['Position', 'Name'], pre:['Chief', 'Deputy', 'Resources Unit', 'Situation Unit', 'Documentation Unit', 'Demobilization Unit', 'Technical Specialists']},
    {k:'6', l:'Logistics Section', t:'table', w:3, rows:10, cols:['Position', 'Name'], pre:['Chief', 'Deputy', 'Support Branch Director', 'Supply Unit', 'Facilities Unit', 'Ground Support Unit', 'Service Branch Director', 'Communications Unit', 'Medical Unit', 'Food Unit']},
    {k:'7', l:'Operations Section', t:'table', w:3, rows:10, cols:['Position', 'Name'], pre:['Chief', 'Deputy', 'Staging Area', 'Branch Director', 'Division/Group', 'Division/Group', 'Air Operations Branch Director', 'Air Tactical Group Supervisor', 'Air Support Group Supervisor', 'Helicopter Coordinator']},
    {k:'8', l:'Finance/Administration Section', t:'table', w:3, rows:6, cols:['Position', 'Name'], pre:['Chief', 'Deputy', 'Time Unit', 'Procurement Unit', 'Comp/Claims Unit', 'Cost Unit']},
    {k:'9n', l:'9. Prepared by (Resources Unit Leader): Name', w:2, n:''}, {k:'9s', l:'Signature', w:2, n:''}, {k:'9dt', l:'Date/Time', t:'dt', w:2, n:''}]},
  '204':{name:'Assignment List', title:'ICS 204 Assignment List', subj:'3', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Branch, Division, Group or Staging Area', w:6},
    {k:'4', l:'Operations Personnel', t:'table', w:6, rows:3, cols:['Position', 'Name', 'Contact Number(s)'], pre:['Operations Section Chief', 'Branch Director', 'Division/Group Supervisor']},
    {k:'5', l:'Resources Assigned', t:'table', w:6, rows:6, cols:['Resource Identifier', 'Leader', '# of Persons', 'Contact (phone, pager, radio frequency, etc.)', 'Reporting Location, Special Equipment and Supplies, Remarks, Notes, Information']},
    {k:'6', l:'Work Assignments', t:'area', rows:4, w:6},
    {k:'7', l:'Special Instructions', t:'area', rows:3, w:6},
    {k:'8', l:'Communications (radio and/or phone contact numbers needed for this assignment)', t:'table', w:6, rows:4, cols:['Name/Function', 'Primary Contact: indicate cell, pager, or radio (frequency/system/channel)']},
    {k:'9n', l:'9. Prepared by: Name', w:2, n:''}, {k:'9p', l:'Position/Title', w:2, n:''}, {k:'9s', l:'Signature', w:1, n:''}, {k:'9dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '206':{name:'Medical Plan', title:'ICS 206 Medical Plan', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Medical Aid Stations', t:'table', w:6, rows:3, cols:['Name', 'Location', 'Contact Number(s)/Frequency', 'Paramedics on Site? (Yes/No)']},
    {k:'4', l:'Transportation (indicate air or ground)', t:'table', w:6, rows:3, cols:['Ambulance Service', 'Location', 'Contact Number(s)/Frequency', 'Level of Service (ALS/BLS)']},
    {k:'5', l:'Hospitals', t:'table', w:6, rows:3, cols:['Hospital Name', 'Address, Latitude & Longitude if Helipad', 'Contact Number(s)/Frequency', 'Travel Time: Air', 'Travel Time: Ground', 'Trauma Center (Yes/Level)', 'Burn Center (Yes/No)', 'Helipad (Yes/No)']},
    {k:'6', l:'Special Medical Emergency Procedures', t:'area', rows:4, w:6},
    {k:'6a', l:'Aviation assets', t:'check', opts:['Aviation assets are utilized for rescue. If assets are used, coordinate with Air Operations.'], w:6, n:''},
    {k:'7n', l:'7. Prepared by (Medical Unit Leader): Name', w:3, n:''}, {k:'7s', l:'Signature', w:3, n:''},
    {k:'8n', l:'8. Approved by (Safety Officer): Name', w:2, n:''}, {k:'8s', l:'Signature', w:2, n:''}, {k:'8dt', l:'Date/Time', t:'dt', w:2, n:''}]},
  '207':{name:'Incident Organization Chart', title:'ICS 207 Incident Organization Chart', subj:'1', chart:'3', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Organization Chart (fill in the names; the chart is drawn from this list)', t:'table', w:6, rows:24, cols:['Position', 'Name'], pre:['Incident Commander(s)', 'Liaison Officer', 'Safety Officer', 'Public Information Officer', 'Operations Section Chief', 'Planning Section Chief', 'Logistics Section Chief', 'Finance/Admin Section Chief', 'Resources Unit Leader', 'Situation Unit Leader', 'Documentation Unit Leader', 'Demobilization Unit Leader', 'Support Branch Director', 'Supply Unit Leader', 'Facilities Unit Leader', 'Ground Support Unit Leader', 'Service Branch Director', 'Communications Unit Leader', 'Medical Unit Leader', 'Food Unit Leader', 'Time Unit Leader', 'Procurement Unit Leader', 'Comp/Claims Unit Leader', 'Cost Unit Leader']},
    {k:'4n', l:'4. Prepared by: Name', w:2, n:''}, {k:'4p', l:'Position/Title', w:2, n:''}, {k:'4s', l:'Signature', w:1, n:''}, {k:'4dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '208':{name:'Safety Message/Plan', title:'ICS 208 Safety Message/Plan', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Safety Message/Expanded Safety Message, Safety Plan, Site Safety Plan', t:'area', rows:12, w:6},
    {k:'4', l:'Site Safety Plan Required?', t:'check', opts:['Yes', 'No'], w:2}, {k:'4l', l:'Approved Site Safety Plan(s) Located At', w:4, n:''},
    {k:'5n', l:'5. Prepared by: Name', w:2, n:''}, {k:'5p', l:'Position/Title', w:2, n:''}, {k:'5s', l:'Signature', w:1, n:''}, {k:'5dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '209':{name:'Incident Status Summary', title:'ICS 209 Incident Status Summary', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Incident Number', w:1}, {k:'3', l:'Report Version', t:'check', opts:['Initial', 'Update', 'Final'], w:2}, {k:'3n', l:'Report #', w:1, n:''},
    {k:'4', l:'Incident Commander(s) & Agency or Organization', w:3}, {k:'5', l:'Incident Management Organization', w:3},
    {k:'6', l:'Incident Start Date/Time', t:'dt', w:2}, {k:'7', l:'Current Incident Size or Area Involved', w:2}, {k:'8', l:'Percent (%) Contained or Completed', w:2},
    {k:'9', l:'Incident Definition', w:4}, {k:'10', l:'Incident Complexity Level', w:2},
    {k:'11f', l:'11. For Time Period: From', t:'dt', w:3, n:''}, {k:'11t', l:'To', t:'dt', w:3, n:''},
    {t:'head', l:'Approval & Routing Information', k:'hA'},
    {k:'12n', l:'12. Prepared By: Name', w:2, n:''}, {k:'12p', l:'Position/Title', w:2, n:''}, {k:'12dt', l:'Date/Time Prepared', t:'dt', w:2, n:''},
    {k:'13', l:'Date/Time Submitted', t:'dt', w:2}, {k:'14n', l:'14. Approved By: Name', w:2, n:''}, {k:'14p', l:'Position/Title', w:2, n:''},
    {k:'15', l:'Primary Location, Organization, or Agency Sent To', w:6},
    {t:'head', l:'Incident Location Information', k:'hL'},
    {k:'16', l:'State', w:1}, {k:'17', l:'County/Parish/Borough', w:2}, {k:'18', l:'City', w:2}, {k:'19', l:'Unit or Other', w:1},
    {k:'20', l:'Incident Jurisdiction', w:3}, {k:'21', l:'Incident Location Ownership', w:3},
    {k:'22', l:'Longitude/Latitude (indicate format)', w:2}, {k:'23', l:'US National Grid Reference', w:2}, {k:'26', l:'UTM Coordinates', w:2},
    {k:'24', l:'Legal Description (township, section, range)', w:3}, {k:'25', l:'Short Location or Area Description', w:3},
    {k:'27', l:'Note any electronic geospatial data included or attached', w:6},
    {t:'head', l:'Incident Summary', k:'hS'},
    {k:'28', l:'Significant Events for the Time Period Reported', t:'area', rows:4, w:6},
    {k:'29', l:'Primary Materials or Hazards Involved', t:'area', rows:2, w:6},
    {k:'30', l:'Damage Assessment Information', t:'table', w:6, rows:4, cols:['Structural Summary', '# Threatened (72 hrs)', '# Damaged', '# Destroyed'], pre:['Single Residences', 'Nonresidential Commercial Property', 'Other Minor Structures', 'Other']},
    {k:'31', l:'Public Status Summary', t:'table', w:3, rows:10, cols:['Number of Civilians (Public) Below', '# This Reporting Period', 'Total # to Date'], pre:['Fatalities', 'With Injuries/Illness', 'Trapped/In Need of Rescue', 'Missing', 'Evacuated', 'Sheltering in Place', 'In Temporary Shelters', 'Have Received Mass Immunizations', 'Require Immunizations', 'In Quarantine']},
    {k:'32', l:'Responder Status Summary', t:'table', w:3, rows:8, cols:['Number of Responders Below', '# This Reporting Period', 'Total # to Date'], pre:['Fatalities', 'With Injuries/Illness', 'Trapped/In Need of Rescue', 'Missing', 'Sheltering in Place', 'Have Received Immunizations', 'Require Immunizations', 'In Quarantine']},
    {k:'33', l:'Life, Safety, and Health Status/Threat Remarks', t:'area', rows:2, w:6},
    {k:'34', l:'Life, Safety, and Health Threat Management', t:'check', opts:['No Likely Threat', 'Potential Future Threat', 'Mass Notifications in Progress', 'Mass Notifications Completed', 'No Evacuation(s) Imminent', 'Planning for Evacuation', 'Planning for Shelter-in-Place', 'Evacuation(s) in Progress', 'Shelter-in-Place in Progress', 'Repopulation in Progress', 'Mass Immunization in Progress', 'Mass Immunization Complete', 'Quarantine in Progress', 'Area Restriction in Effect'], w:6},
    {k:'35', l:'Weather Concerns (synopsis of current and predicted weather)', t:'area', rows:2, w:6},
    {k:'36', l:'Projected Incident Activity, Potential, Movement, Escalation, or Spread (12, 24, 48 and 72 hours, and after 72 hours)', t:'area', rows:4, w:6},
    {k:'37', l:'Strategic Objectives', t:'area', rows:2, w:6},
    {t:'head', l:'Incident Situation', k:'hI'},
    {k:'38', l:'Current Incident Threat Summary and Risk Information (12, 24, 48 and 72 hours, and after 72 hours)', t:'area', rows:3, w:6},
    {k:'39', l:'Critical Resource Needs (12, 24, 48 and 72 hours, and after 72 hours)', t:'area', rows:3, w:6},
    {k:'40', l:'Strategic Discussion: explain the relation of overall strategy, constraints, and current available information', t:'area', rows:3, w:6},
    {k:'41', l:'Planned Actions for Next Operational Period', t:'area', rows:3, w:6},
    {k:'42', l:'Projected Final Incident Size/Area', w:2}, {k:'43', l:'Anticipated Incident Management Completion Date', t:'date', w:2}, {k:'44', l:'Projected Significant Resource Demobilization Start Date', t:'date', w:2},
    {k:'45', l:'Estimated Incident Costs to Date', w:3}, {k:'46', l:'Projected Final Incident Cost Estimate', w:3},
    {k:'47', l:'Remarks', t:'area', rows:3, w:6},
    {k:'48', l:'Incident Resource Commitment Summary', t:'table', w:6, rows:5, cols:['49. Agency or Organization', '50. Resources (kind/type and number)', '51. Additional Personnel not assigned to a resource', '52. Total Personnel'], n:''},
    {k:'53', l:'Total Resources (all agencies)', w:6, n:''},
    {k:'54', l:'Cooperating and Assisting Organizations Not Listed Above', t:'area', rows:2, w:6}]},
  '210':{name:'Resource Status Change', title:'ICS 210 Resource Status Change', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:4}, {k:'2', l:'Incident Number', w:2},
    {k:'3', l:'Resource Status Changes', t:'table', w:6, rows:8, n:'', cols:['3. Resource Number', '4. New Status (Available, Assigned, O/S)', '5. From (Assignment and Status)', '6. To (Assignment and Status)', '7. Time and Date of Change']},
    {k:'8', l:'Comments', t:'area', rows:3, w:6},
    {k:'9n', l:'9. Prepared by: Name', w:2, n:''}, {k:'9p', l:'Position/Title', w:2, n:''}, {k:'9s', l:'Signature', w:1, n:''}, {k:'9dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '213RR':{name:'Resource Request Message', title:'ICS 213 RR Resource Request Message', subj:'3', fields:[
    {k:'1', l:'Incident Name', w:3}, {k:'2', l:'Date/Time', t:'dt', w:1}, {k:'3', l:'Resource Request Number', w:2},
    {t:'head', l:'Requestor', k:'hR'},
    {k:'4', l:'Order (use additional forms when requesting different resource sources of supply)', t:'table', w:6, rows:5, cols:['Qty', 'Kind', 'Type', 'Detailed Item Description (vital characteristics, brand, specs, experience, size, etc.)', 'Required Arrival Date and Time', 'Estimated', 'Cost']},
    {k:'5', l:'Requested Delivery/Reporting Location', w:6},
    {k:'6', l:'Suitable Substitutes and/or Suggested Sources', t:'area', rows:2, w:6},
    {k:'7n', l:'7. Requested by: Name/Position', w:2, n:''}, {k:'8', l:'Priority', t:'check', opts:['Urgent', 'Routine', 'Low'], w:2}, {k:'9', l:'Section Chief Approval', w:2},
    {t:'head', l:'Logistics', k:'hLg'},
    {k:'10', l:'Logistics Order Number', w:2}, {k:'11', l:'Supplier Phone/Fax/Email', w:2}, {k:'12', l:'Name of Supplier/POC', w:2},
    {k:'13', l:'Notes', t:'area', rows:2, w:6},
    {k:'14', l:'Approval Signature of Auth Logistics Rep', w:2}, {k:'14dt', l:'Date/Time', t:'dt', w:2, n:''}, {k:'15', l:'Order Placed by', t:'check', opts:['SPUL', 'PROC'], w:2},
    {t:'head', l:'Finance', k:'hF'},
    {k:'16', l:'Reply/Comments from Finance', t:'area', rows:2, w:6},
    {k:'17', l:'Finance Section Signature', w:3}, {k:'17dt', l:'Date/Time', t:'dt', w:3, n:''}]},
  '215':{name:'Operational Planning Worksheet', title:'ICS 215 Operational Planning Worksheet', subj:'1', land:true, fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Incident Number', w:1}, {k:'3', l:'Date/Time Prepared', t:'dt', w:1},
    {k:'4f', l:'4. Operational Period (Date/Time): From', t:'dt', w:1, n:''}, {k:'4t', l:'To', t:'dt', w:1, n:''},
    {k:'tbl', l:'Work assignments and resources', t:'table', w:6, rows:8, n:'', cols:['5. Branch', '6. Division, Group, or Other', '7. Work Assignment & Special Instructions', '8. Resource (Kind/Type)', 'Required', 'Have', 'Need', '9. Overhead Position(s)', '10. Special Equipment & Supplies', '11. Reporting Location', '12. Requested Arrival Time']},
    {k:'14r', l:'14. Total Resources Required', w:2, n:''}, {k:'14h', l:'Total Resources Have on Hand', w:2, n:''}, {k:'14n', l:'Total Resources Need to Order', w:2, n:''},
    {k:'15n', l:'15. Prepared by: Name', w:2, n:''}, {k:'15p', l:'Position/Title', w:2, n:''}, {k:'15s', l:'Signature', w:1, n:''}, {k:'15dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '215A':{name:'Incident Action Plan Safety Analysis', title:'ICS 215A Incident Action Plan Safety Analysis', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Incident Number', w:1}, {k:'3', l:'Date/Time Prepared', t:'dt', w:1},
    {k:'4f', l:'4. Operational Period (Date/Time): From', t:'dt', w:1, n:''}, {k:'4t', l:'To', t:'dt', w:1, n:''},
    {k:'5', l:'Safety analysis', t:'table', w:6, rows:8, n:'', cols:['Incident Area', 'Hazards/Risks', 'Mitigations']},
    {k:'6n', l:'6. Prepared by (Safety Officer): Name', w:3, n:''}, {k:'6s', l:'Signature', w:3, n:''},
    {k:'7n', l:'7. Prepared by (Operations Section Chief): Name', w:2, n:''}, {k:'7s', l:'Signature', w:2, n:''}, {k:'7dt', l:'Date/Time', t:'dt', w:2, n:''}]},
  '217A':{name:'Communications Resource Availability Worksheet', title:'ICS 217A Communications Resource Availability Worksheet', subj:'1', land:true, fields:[
    {k:'1', l:'Incident or Event Name', w:2}, {k:'2', l:'Date/Time (optional)', t:'dt', w:1}, {k:'3', l:'Frequency Band', w:1}, {k:'4', l:'Description', w:2},
    {k:'5', l:'Channels (as programmed in a mobile or portable radio; repeaters and bases with RX and TX reversed)', t:'table', w:6, rows:20, cols:['Ch #', 'Channel Configuration', 'Channel Name/Trunked Radio System Talkgroup', 'Eligible Users', 'RX Freq N or W', 'RX Tone/NAC', 'TX Freq N or W', 'TX Tone/NAC', 'Mode (A, D, or M)', 'Remarks']}]},
  '218':{name:'Support Vehicle/Equipment Inventory', title:'ICS 218 Support Vehicle/Equipment Inventory', subj:'1', land:true, fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Incident Number', w:1}, {k:'3', l:'Date/Time Prepared', t:'dt', w:1}, {k:'4', l:'Vehicle/Equipment Category', w:2},
    {k:'5', l:'Vehicle/Equipment Information', t:'table', w:6, rows:8, cols:['Order Request Number', 'Incident ID No.', 'Vehicle or Equipment Classification', 'Vehicle or Equipment Make', 'Category/Kind/Type, Capacity, or Size', 'Vehicle or Equipment Features', 'Agency or Owner', 'Operator Name or Contact', 'Vehicle License or ID No.', 'Incident Assignment', 'Incident Start Date and Time', 'Incident Release Date and Time']},
    {k:'6n', l:'6. Prepared by: Name', w:2, n:''}, {k:'6p', l:'Position/Title', w:2, n:''}, {k:'6s', l:'Signature', w:1, n:''}, {k:'6dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '220':{name:'Air Operations Summary', title:'ICS 220 Air Operations Summary', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3r', l:'3. Sunrise', t:'time', w:1, n:''}, {k:'3s', l:'Sunset', t:'time', w:1, n:''},
    {k:'5m', l:'5. Ready Alert Aircraft: Medivac', w:2, n:''}, {k:'5n', l:'New Incident', w:2, n:''},
    {k:'4', l:'Remarks (safety notes, hazards, air operations special equipment, etc.)', t:'area', rows:3, w:6},
    {k:'6n', l:'6. Temporary Flight Restriction Number', w:2, n:''}, {k:'6a', l:'Altitude', w:2, n:''}, {k:'6c', l:'Center Point', w:2, n:''},
    {k:'7', l:'Personnel', t:'table', w:3, rows:5, cols:['Position', 'Name', 'Phone'], pre:['Air Operations Branch Director', 'Air Support Group Supervisor', 'Air Tactical Group Supervisor', 'Helicopter Coordinator', 'Fixed-Wing Coordinator']},
    {k:'8', l:'Frequencies', t:'table', w:3, rows:7, cols:['Function', 'Frequency'], pre:['Air/Air Fixed-Wing', 'Air/Air Rotary-Wing (Flight Following)', 'Air/Ground', 'Command', 'Deck Coordinator', 'Take-Off & Landing Coordinator', 'Air Guard']},
    {k:'9', l:'Fixed-Wing (certified as Air Tactical Group or Fixed-Wing Coordinator)', t:'table', w:6, rows:3, cols:['Fixed-Wing Type', 'FAA N #', 'Base', 'Available', 'Start', 'Remarks']},
    {k:'10', l:'Helicopters', t:'table', w:6, rows:4, cols:['FAA N #', 'Type', 'Make/Model', 'Base', 'Available', 'Start', 'Remarks']},
    {k:'11', l:'Tasks (Type of Mission)', t:'table', w:6, rows:4, cols:['Task', 'Name', 'Start Time', 'Fly From', 'Fly To']},
    {k:'12n', l:'12. Prepared by: Name', w:2, n:''}, {k:'12p', l:'Position/Title', w:2, n:''}, {k:'12s', l:'Signature', w:1, n:''}, {k:'12dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '221':{name:'Demobilization Check-Out', title:'ICS 221 Demobilization Check-Out', subj:'4', fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Incident Number', w:2}, {k:'3', l:'Planned Release Date/Time', t:'dt', w:2},
    {k:'4', l:'Resource or Personnel Released', w:4}, {k:'5', l:'Order Request Number', w:2},
    {k:'6', l:'Resource or Personnel: you and your resources are being released. Your release is not complete until you have checked out with the units below.', t:'table', w:6, rows:9, cols:['Unit/Manager', 'Remarks', 'Name', 'Signature'], pre:['Logistics Section: Supply Unit', 'Logistics Section: Communications Unit', 'Logistics Section: Facilities Unit', 'Logistics Section: Ground Support Unit', 'Planning Section: Documentation Unit', 'Finance/Admin Section: Time Unit', 'Other Section/Staff', 'Other Section/Staff', 'Other Section/Staff']},
    {k:'7', l:'Remarks', t:'area', rows:3, w:6},
    {t:'head', l:'8. Travel Information', k:'h8'},
    {k:'8r', l:'Room Overnight', t:'check', opts:['Yes', 'No'], w:2, n:''}, {k:'8e', l:'Estimated Time of Departure', t:'dt', w:2, n:''}, {k:'8a', l:'Actual Release Date/Time', t:'dt', w:2, n:''},
    {k:'8d', l:'Destination', w:2, n:''}, {k:'8t', l:'Estimated Time of Arrival', t:'dt', w:2, n:''}, {k:'8m', l:'Travel Method', w:2, n:''},
    {k:'8c', l:'Contact Information While Traveling', w:3, n:''}, {k:'8mf', l:'Manifest (Yes/No) and Number', w:1, n:''}, {k:'8n', l:'Area/Agency/Region Notified', w:2, n:''},
    {t:'head', l:'9. Reassignment Information', k:'h9'},
    {k:'9y', l:'Reassigned', t:'check', opts:['Yes', 'No'], w:1, n:''}, {k:'9i', l:'Incident Name', w:2, n:''}, {k:'9n', l:'Incident Number', w:1, n:''}, {k:'9l', l:'Location', w:1, n:''}, {k:'9o', l:'Order Request Number', w:1, n:''},
    {k:'10n', l:'10. Prepared by: Name', w:2, n:''}, {k:'10p', l:'Position/Title', w:2, n:''}, {k:'10s', l:'Signature', w:1, n:''}, {k:'10dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '225':{name:'Incident Personnel Performance Rating', title:'ICS 225 Incident Personnel Performance Rating', subj:'1', inc:'2', fields:[
    {k:'1', l:'Name', w:2}, {k:'2', l:'Incident Name and Number', w:2}, {k:'5', l:'Position Held on Incident', w:2},
    {k:'3', l:'Home Unit Address', w:3}, {k:'4', l:'Incident Agency and Address', w:3},
    {k:'6f', l:'6. Date(s) of Assignment: From', t:'date', w:1, n:''}, {k:'6t', l:'To', t:'date', w:1, n:''}, {k:'7', l:'Incident Complexity Level', t:'check', opts:['1', '2', '3', '4', '5'], w:2}, {k:'8', l:'Incident Definition', w:2},
    {k:'9', l:'Evaluation (rate 0 Unacceptable, 1 Needs Improvement, 2 Meets Standards, 3 Exceeds Standards, or N/A)', t:'table', w:6, rows:10, cols:['Rating Factors', 'Rating', 'Remarks'], pre:['Knowledge of the Job/Professional Competence', 'Ability to Obtain Performance/Results', 'Planning/Preparedness', 'Communications', 'Judgment/Decisions Under Stress', 'Initiative', 'Adaptability/Attitude', 'Physical Ability for the Job', 'Safety', 'Other']},
    {k:'10', l:'Remarks', t:'area', rows:3, w:6},
    {k:'11n', l:'11. Rated Individual (this rating has been discussed with me): Name', w:3, n:''}, {k:'11s', l:'Signature', w:2, n:''}, {k:'11d', l:'Date/Time', t:'dt', w:1, n:''},
    {k:'12n', l:'12. Rated by: Name', w:2, n:''}, {k:'12s', l:'Signature', w:1, n:''}, {k:'12h', l:'Home Unit/Agency', w:1, n:''}, {k:'12p', l:'Position Held on Incident', w:1, n:''}, {k:'12d', l:'Date/Time', t:'dt', w:1, n:''}]},
  '213':{name:'General Message', title:'ICS 213 General Message', subj:'4', fields:[
    {k:'1', l:'Incident Name (optional)', w:6},
    {k:'2', l:'To (Name and Position)', w:3}, {k:'3', l:'From (Name and Position)', w:3},
    {k:'4', l:'Subject', w:4}, {k:'5', l:'Date', t:'date', w:1}, {k:'6', l:'Time', t:'time', w:1},
    {k:'7', l:'Message', t:'area', rows:9, w:6},
    {k:'8n', l:'8. Approved by: Name', w:2, n:''}, {k:'8s', l:'Signature', w:2, n:''}, {k:'8p', l:'Position/Title', w:2, n:''}],
    reply:[{k:'9', l:'Reply', t:'area', rows:6, w:6}, {k:'10n', l:'10. Replied by: Name', w:2, n:''}, {k:'10p', l:'Position/Title', w:2, n:''}, {k:'10s', l:'Signature', w:2, n:''}, {k:'10dt', l:'Date/Time', t:'dt', w:3, n:''}]},
  '205':{name:'Incident Radio Communications Plan', title:'ICS 205 Incident Radio Communications Plan', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Date/Time Prepared', t:'dt', w:2},
    {t:'head', l:'3. Operational Period', k:'h3'}, {k:'3df', l:'Date From', t:'date', w:1, n:''}, {k:'3dt', l:'Date To', t:'date', w:1, n:''}, {k:'3tf', l:'Time From', t:'time', w:1, n:''}, {k:'3tt', l:'Time To', t:'time', w:1, n:''},
    {k:'4', l:'Basic Radio Channel Use', t:'table', w:6, rows:8, cols:['Zone Grp.', 'Ch #', 'Function', 'Channel Name/Trunked Radio System Talkgroup', 'Assignment', 'RX Freq N or W', 'RX Tone/NAC', 'TX Freq N or W', 'TX Tone/NAC', 'Mode (A, D, or M)', 'Remarks']},
    {k:'5', l:'Special Instructions', t:'area', rows:3, w:6},
    {k:'6n', l:'6. Prepared by (Communications Unit Leader): Name', w:2, n:''}, {k:'6s', l:'Signature', w:2, n:''}, {k:'6dt', l:'Date/Time', t:'dt', w:2, n:''}]},
  '205A':{name:'Communications List', title:'ICS 205A Communications List', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Basic Local Communications Information', t:'table', w:6, rows:10, cols:['Incident Assigned Position', 'Name (Alphabetized)', 'Method(s) of Contact (phone, pager, cell, etc.)']},
    {k:'4n', l:'4. Prepared by: Name', w:2, n:''}, {k:'4p', l:'Position/Title', w:2, n:''}, {k:'4s', l:'Signature', w:1, n:''}, {k:'4dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '211':{name:'Incident Check-In List', title:'ICS 211 Incident Check-In List', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Incident Number', w:1},
    {k:'3', l:'Check-In Location', t:'check', opts:['Base', 'Camp', 'Staging Area', 'ICP', 'Helibase', 'Other'], w:2}, {k:'4', l:'Start Date/Time', t:'dt', w:1},
    {k:'tbl', l:'Check-In Information (use reverse of form for remarks or comments)', t:'table', w:6, rows:8, n:'', cols:['5. Resource (State, Agency, Category, Kind, Type, Name or Identifier, ST or TF)', '6. Order Request #', '7. Date/Time Check-In', "8. Leader's Name", '9. Total Number of Personnel', '10. Incident Contact Information', '11. Home Unit or Agency', '12. Departure Point, Date and Time', '13. Method of Travel', '14. Incident Assignment', '15. Other Qualifications', '16. Data Provided to Resources Unit']},
    {k:'17n', l:'17. Prepared by: Name', w:2, n:''}, {k:'17p', l:'Position/Title', w:2, n:''}, {k:'17s', l:'Signature', w:1, n:''}, {k:'17dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '214':{name:'Activity Log', title:'ICS 214 Activity Log', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Name', w:2}, {k:'4', l:'ICS Position', w:2}, {k:'5', l:'Home Agency (and Unit)', w:2},
    {k:'6', l:'Resources Assigned', t:'table', w:6, rows:5, cols:['Name', 'ICS Position', 'Home Agency (and Unit)']},
    {k:'7', l:'Activity Log', t:'table', w:6, rows:12, cols:['Date/Time', 'Notable Activities'], now:0},
    {k:'8n', l:'8. Prepared by: Name', w:2, n:''}, {k:'8p', l:'Position/Title', w:2, n:''}, {k:'8s', l:'Signature', w:1, n:''}, {k:'8dt', l:'Date/Time', t:'dt', w:1, n:''}]},
  '309':{name:'Communications Log', title:'ICS 309 Communications Log', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2},
    {k:'2f', l:'2. Operational Period (Date/Time): From', t:'dt', w:2, n:''}, {k:'2t', l:'To', t:'dt', w:2, n:''},
    {k:'3', l:'Radio Net Name or Position/Tactical Call', w:2}, {k:'4n', l:'4. Radio Operator: Name', w:2, n:''}, {k:'4c', l:'Call Sign', w:2, n:''},
    {k:'5', l:'Communications Log', t:'table', w:6, rows:15, tm:1, cols:['Time', 'From: Call Sign/ID', 'From: Msg #', 'To: Call Sign/ID', 'To: Msg #', 'Message'], now:0},
    {k:'6', l:'Prepared By', w:3}, {k:'7', l:'Date & Time Prepared', t:'dt', w:3}]},
  // 3.72.0: the hazmat plan and the two Coast Guard forms at the back of FEMA's booklet
  '208HM':{name:'Site Safety and Control Plan (hazmat)', title:'ICS 208 HM Site Safety and Control Plan', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2', l:'Date and Time Prepared', t:'dt', w:2}, {k:'3', l:'Operational Period', w:2},
    {t:'head', l:'Section I. Site Information', k:'s1'}, {k:'4', l:'Incident Location', w:6},
    {t:'head', l:'Section II. Organization', k:'s2'}, {k:'5', l:'Incident Commander', w:2}, {k:'6', l:'HM Group Supervisor', w:2}, {k:'7', l:'Tech. Specialist - HM Reference', w:2},
    {k:'8', l:'Safety Officer', w:2}, {k:'9', l:'Entry Leader', w:2}, {k:'10', l:'Site Access Control Leader', w:2}, {k:'11', l:'Asst. Safety Officer - HM', w:2}, {k:'12', l:'Decontamination Leader', w:2}, {k:'13', l:'Safe Refuge Area Mgr', w:2},
    {k:'14', l:'Environmental Health', w:2}, {k:'15', l:'Other (position and name)', w:2}, {k:'16', l:'Other (position and name)', w:2},
    {k:'17', l:'Entry Team (Buddy System)', t:'table', w:3, rows:4, cols:['Team', 'Name', 'PPE Level'], pre:['Entry 1', 'Entry 2', 'Entry 3', 'Entry 4']}, {k:'18', l:'Decontamination Element', t:'table', w:3, rows:4, cols:['Team', 'Name', 'PPE Level'], pre:['Decon 1', 'Decon 2', 'Decon 3', 'Decon 4']},
    {t:'head', l:'Section III. Hazard/Risk Analysis', k:'s3'}, {k:'19', l:'Material', t:'table', w:6, rows:4, cw:[22, 10], cols:['Material', 'Container Type', 'Qty.', 'Phys. State', 'pH', 'IDLH', 'F.P.', 'I.T.', 'V.P.', 'V.D.', 'S.G.', 'LEL', 'UEL']}, {k:'19c', l:'Comment', t:'area', rows:2, w:6, n:''},
    {t:'head', l:'Section IV. Hazard Monitoring', k:'s4'}, {k:'20', l:'LEL Instrument(s)', w:3}, {k:'21', l:'O2 Instrument(s)', w:3}, {k:'22', l:'Toxicity/PPM Instrument(s)', w:3}, {k:'23', l:'Radiological Instrument(s)', w:3}, {k:'23c', l:'Comment', t:'area', rows:2, w:6, n:''},
    {t:'head', l:'Section V. Decontamination Procedures', k:'s5'}, {k:'24', l:'Standard Decontamination Procedures', t:'check', opts:['Yes', 'No'], w:2}, {k:'24c', l:'Comment', w:4, n:''},
    {t:'head', l:'Section VI. Site Communications', k:'s6'}, {k:'25', l:'Command Frequency', w:2}, {k:'26', l:'Tactical Frequency', w:2}, {k:'27', l:'Entry Frequency', w:2},
    {t:'head', l:'Section VII. Medical Assistance', k:'s7'}, {k:'28', l:'Medical Monitoring', t:'check', opts:['Yes', 'No'], w:2}, {k:'29', l:'Medical Treatment and Transport In-place', t:'check', opts:['Yes', 'No'], w:4}, {k:'29c', l:'Comment', t:'area', rows:2, w:6, n:''},
    {t:'head', l:'Section VIII. Site Map', k:'s8'}, {k:'30', l:'Site Map (describe it, or attach a map)', t:'area', rows:5, w:6}, {k:'30c', l:'Shown on the map', t:'check', opts:['Weather', 'Command Post', 'Zones', 'Assembly Areas', 'Escape Routes', 'Other'], w:6, n:''},
    {t:'head', l:'Section IX. Entry Objectives', k:'s9'}, {k:'31', l:'Entry Objectives', t:'area', rows:4, w:6},
    {t:'head', l:'Section X. SOPs and Safe Work Practices', k:'s10'}, {k:'32', l:'Modifications to Documented SOPs or Work Practices', t:'check', opts:['Yes', 'No'], w:3}, {k:'32c', l:'Comment', w:3, n:''},
    {t:'head', l:'Section XI. Emergency Procedures', k:'s11'}, {k:'33', l:'Emergency Procedures', t:'area', rows:4, w:6},
    {t:'head', l:'Section XII. Safety Briefing', k:'s12'}, {k:'34', l:'Asst. Safety Officer - HM Signature', w:3}, {k:'34t', l:'Safety Briefing Completed (Time)', t:'time', w:3, n:''}, {k:'35', l:'HM Group Supervisor Signature', w:3}, {k:'36', l:'Incident Commander Signature', w:3}]},
  '230CG':{name:'Daily Meeting Schedule (Coast Guard)', title:'ICS 230-CG Daily Meeting Schedule', tag:'ICS 230-CG', subj:'1', fields:[
    {k:'1', l:'Incident Name', w:2}, {k:'2f', l:'2. Operational Period (Date/Time): From', t:'dt', w:2, n:''}, {k:'2t', l:'To', t:'dt', w:2, n:''},
    {k:'3', l:'Meeting Schedule (commonly-held meetings are included)', t:'table', w:6, rows:9, cw:[12, 18, 28, 24, 18], cols:['Date/Time', 'Meeting Name', 'Purpose', 'Attendees', 'Location'], pre:[
      ['', 'Unified Command Objectives Meeting', 'Review/identify objectives for the next operational period', 'Unified Command members', ''], ['', 'Command and General Staff Meeting', 'UC presents direction to Command and General Staff', 'UC, Command Staff, General Staff, DOCL, SITL', ''],
      ['', 'Tactics Meeting', 'Develop primary and alternate strategies to meet Incident Objectives for the next Operational Period', 'PSC, OPS, LSC, RESL, SITL, SOFR, DOCL, COML, THSP', ''],
      ['', 'Planning Meeting', 'Review status and finalize strategies/tactics and assignments for the next Operational Period; get tacit approval of the IAP', 'UC, Command Staff, General Staff, SITL, DOCL, THSP', ''],
      ['', 'Operations Briefing', 'Present the IAP and assignments to the Supervisors/Leaders for the next Operational Period', 'IC/UC, Command Staff, General Staff, Branch Directors, Div./Grp. Sups., Task Force/Strike Team Leaders, Unit Leaders', '']]},
    {k:'4n', l:'4. Prepared by (Situation Unit Leader)', w:4, n:''}, {k:'4dt', l:'Date/Time', t:'dt', w:2, n:''}]},
  '233CG':{name:'Incident Open Action Tracker (Coast Guard)', title:'ICS 233-CG Incident Open Action Tracker', tag:'ICS 233-CG', subj:'1', land:true, fields:[
    {k:'1', l:'Incident Name', w:6},
    {k:'tbl', l:'Open actions (No. is block 2)', t:'table', w:6, rows:20, num:1, n:'', cw:[34, 14, 8, 10, 14, 10, 10], cols:['3. Item', '4. For/POC', '5. Briefed POC (X)', '6. Start Date', '7. Status', '8. Target Date', '9. Actual Date']}]},
  // CommsUnit's own layouts, with the same blocks as Winlink's Radio Net Log and the state's EMD-078
  'NETLOG':{name:'Net check-ins and traffic', title:'Radio Net Log', tag:'Radio Net Log', group:1, subj:'1', fields:[
    {k:'1', l:'Incident or Net Name', w:4}, {k:'freq', l:'Repeater or Frequency', w:2, n:''},
    {t:'head', l:'2. Operational Period', k:'h2'}, {k:'2df', l:'Date From', t:'date', w:1, n:''}, {k:'2dt', l:'Date To', t:'date', w:1, n:''}, {k:'2tf', l:'Time From', t:'time', w:1, n:''}, {k:'2tt', l:'Time To', t:'time', w:1, n:''},
    {k:'3', l:'Name/Position (NCS)', w:3}, {k:'4', l:'Name/Position (Backup)', w:3},
    {k:'5', l:'Check-ins', t:'table', w:6, rows:25, num:1, n:'', now:2, tm:1, clk:[2, 3], cw:[15, 25, 11, 11, 38], cols:['Call Sign', 'Location or Tactical Call', 'Check in', 'Check out', 'Comments (be brief)']},
    {k:'6', l:'Comments or Additional Information', t:'area', rows:3, w:6, n:''}]},
  'EMD078':{name:'Emergency Worker Daily Activity Report', title:'State of Washington Emergency Worker Daily Activity Report (EMD-078)', tag:'EMD-078', group:1, subj:'1', msn:'msn', fields:[
    {k:'cty', l:'County In Which Mission Took Place', w:4, n:''}, {k:'msn', l:'State Mission Number', w:2, n:''},
    {k:'1', l:'Mission Name', w:4, n:''}, {k:'df', l:'Date', t:'date', w:1, n:''}, {k:'dt', l:'Date To', t:'date', w:1, n:''},
    {k:'unit', l:'Unit Name', w:2, n:''}, {k:'addr', l:'Unit Address', w:4, n:''},
    {k:'d1', l:'Date of the first Time In and Out', t:'date', w:3, n:''}, {k:'d2', l:'Date of the second Time In and Out', t:'date', w:3, n:''},
    {k:'tbl', l:'Emergency workers (actual incident check in and out times)', t:'table', w:6, rows:24, num:1, n:'', cw:[27, 15, 14, 7.5, 7.5, 7.5, 7.5, 7, 7], cols:['Emergency Worker Name', 'County & Card #', 'Incident Assignment', 'Time In', 'Time Out', 'Time In', 'Time Out', 'Total Hours', 'Total Miles']},
    {k:'tp', l:'Total Personnel', w:2, n:''}, {k:'th', l:'Total Hours', w:2, n:''}, {k:'tm', l:'Total Mileage', w:2, n:''},
    {t:'head', l:'This form must be signed by the local emergency management director/coordinator or a sheriff\'s deputy. By my signature below, I certify that these persons did participate in this mission in accordance with WAC 118-04-220:', k:'hs'},
    {k:'sn', l:'Print Name and Title', w:3, n:''}, {k:'ss', l:'Signature and Date', w:3, n:''}]}
};
// 3.72.0: what a form is called: ICS and its number, unless it has a name of its own
const formTag = type => (FORMDEFS[type] || {}).tag || (/^\d/.test(type) ? 'ICS ' + type.replace(/HM$/, ' HM') : type);
// FORMDEFS's numeric keys come first in any object, so the list order is worked out: 201, 202, ... 205, 205A, 206 ...
// The local date (YYYY-MM-DD): toISOString gives the UTC date, which is tomorrow on a West Coast evening.
const localDay = d => d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
const FORMORDER = () => Object.keys(FORMDEFS).sort((a, b) => (parseInt(a) || 1e6) - (parseInt(b) || 1e6) || a.localeCompare(b));
// 3.72.0: incidents. Forms are kept together by their incident name. An incident may have a state mission number (Washington's
// Emergency Management Division gives one), which goes after the name on every form: "Windstorm, Mission 26-1234". It often
// comes hours after the first form, so a draft gets it the next time it's saved, printed or sent; a sent form stays as it was.
const INC = {
  l:[],
  load(){ try { const v = JSON.parse(localStorage.getItem('dws.incidents') || '[]'); if (Array.isArray(v)) this.l = v.filter(x => x && x.name); } catch(e){ QUIET(e); } },
  keep(){ try { localStorage.setItem('dws.incidents', JSON.stringify(this.l.slice(0, 200))); } catch(e){ QUIET(e); } },
  parse(s){ s = String(s || '').trim().replace(/\s+/g, ' '); const m = /^(.*?),? *Mission(?: (?:No\.?|Number|#))? *#?([A-Z0-9][A-Z0-9-]*\d[A-Z0-9-]*)$/i.exec(s); return m && m[1] ? {name:m[1], mission:m[2].toUpperCase()} : {name:s, mission:''}; },
  id(name){ return name.toLowerCase(); },
  get(name){ return this.l.find(x => this.id(x.name) === this.id(this.parse(name).name)); },
  // a name (and a number, when there is one) seen on a form or typed here. mission: null until one is known, '' once it's taken off
  learn(s, mission){ const p = this.parse(s); if (!p.name) return; let x = this.get(p.name); if (!x) { x = {name:p.name, mission:null}; this.l.unshift(x); } const m = String(mission || p.mission || '').trim().toUpperCase(); if (m && x.mission == null) x.mission = m; return x; },
  full(s){ const p = this.parse(s), x = p.name && this.get(p.name), m = x && x.mission != null ? x.mission : p.mission; return m || p.mission ? (m ? p.name + ', Mission ' + m : p.name) : String(s || '').trim(); },
  get cur(){ return localStorage.getItem('dws.formIncident') || ''; },
  set cur(v){ try { localStorage.setItem('dws.formIncident', this.parse(v).name); } catch(e){ QUIET(e); } },
  key(type){ return (FORMDEFS[type] || {}).inc || '1'; },
  of(f){ return this.parse(((f.data || {})[this.key(f.type)]) || '').name; },
  fill(type, d){   // the name and number as this form wants them: the state's form has a box for each
    const k = this.key(type), def = FORMDEFS[type], v = (d[k] || '').trim(); if (!v) return d;
    const x = this.learn(v, def.msn && d[def.msn]); if (def.msn) { d[k] = x.name; const n = (d[def.msn] || '').trim().toUpperCase(); if (!n || (x.was || []).includes(n)) d[def.msn] = x.mission || ''; } else d[k] = this.full(v);
    return d;
  },
  async add(){ const n = await ASK.text('Name of the incident, event or exercise:', ''); if (n === null || !n.trim()) return FORMS.render(); this.cur = this.learn(n).name; this.keep(); FORMS.render(); },
  async number(){
    const x = this.get(this.cur) || this.learn(this.cur); if (!x) { toast('Choose or add an incident first.', true); return; }
    const n = await ASK.text('State mission number for ' + x.name + ':\n\nIn Washington, the Emergency Management Division gives it. It goes after the incident name on new forms and on your drafts. Leave it empty to take it off.', x.mission || ''); if (n === null) return;
    if (x.mission) x.was = (x.was || []).concat(x.mission); x.mission = this.parse('x, Mission ' + n.trim()).mission || n.trim().toUpperCase(); x.was = (x.was || []).filter(y => y !== x.mission); this.keep(); FORMS.render(); FORMS.renamed(); toast(x.mission ? 'Forms for this incident now say "' + this.full(x.name) + '".' : 'Mission number taken off ' + x.name + '.');
  }
};
INC.load();
// ICS 207: the organization chart, drawn from the position list.
function orgChart(rows){
  const name = p => { const r = (rows || []).find(x => (x[0] || '').toLowerCase() === p.toLowerCase()); return r ? (r[1] || '') : ''; };
  const box = (p, cls) => `<div class="oc-b${cls ? ' ' + cls : ''}"><div class="oc-p">${esc(p)}</div><div class="oc-n">${esc(name(p)) || '&nbsp;'}</div></div>`;
  const known = new Set(['Incident Commander(s)', 'Liaison Officer', 'Safety Officer', 'Public Information Officer', 'Operations Section Chief', 'Planning Section Chief', 'Logistics Section Chief', 'Finance/Admin Section Chief', 'Resources Unit Leader', 'Situation Unit Leader', 'Documentation Unit Leader', 'Demobilization Unit Leader', 'Support Branch Director', 'Supply Unit Leader', 'Facilities Unit Leader', 'Ground Support Unit Leader', 'Service Branch Director', 'Communications Unit Leader', 'Medical Unit Leader', 'Food Unit Leader', 'Time Unit Leader', 'Procurement Unit Leader', 'Comp/Claims Unit Leader', 'Cost Unit Leader'].map(x => x.toLowerCase()));
  const extra = (rows || []).filter(r => r[0] && !known.has(r[0].toLowerCase()) && (r[1] || '').trim());   // added positions (branches, divisions, groups) go under Operations
  const col = (head, units) => `<div class="oc-col">${box(head, 'sec')}${units.map(u => box(u)).join('')}</div>`;
  return `<div class="ochart"><div class="oc-top">${box('Incident Commander(s)', 'ic')}<div class="oc-staff">${box('Liaison Officer')}${box('Safety Officer')}${box('Public Information Officer')}</div></div>
    <div class="oc-secs">
      <div class="oc-col">${box('Operations Section Chief', 'sec')}${extra.map(r => `<div class="oc-b"><div class="oc-p">${esc(r[0])}</div><div class="oc-n">${esc(r[1])}</div></div>`).join('')}</div>
      ${col('Planning Section Chief', ['Resources Unit Leader', 'Situation Unit Leader', 'Documentation Unit Leader', 'Demobilization Unit Leader'])}
      ${col('Logistics Section Chief', ['Support Branch Director', 'Supply Unit Leader', 'Facilities Unit Leader', 'Ground Support Unit Leader', 'Service Branch Director', 'Communications Unit Leader', 'Medical Unit Leader', 'Food Unit Leader'])}
      ${col('Finance/Admin Section Chief', ['Time Unit Leader', 'Procurement Unit Leader', 'Comp/Claims Unit Leader', 'Cost Unit Leader'])}
    </div></div>`;
}
const OCHART_CSS = '.ochart{margin-top:10px}.oc-top{display:flex;flex-direction:column;align-items:center;gap:8px}.oc-staff{display:flex;gap:8px;flex-wrap:wrap;justify-content:center}.oc-secs{display:grid;grid-template-columns:repeat(4,1fr);gap:8px;margin-top:12px}.oc-col{display:flex;flex-direction:column;gap:5px}.oc-b{border:1px solid #888;border-radius:4px;padding:3px 6px;min-width:120px}.oc-b.ic{border-width:2px;min-width:200px}.oc-b.sec{border-width:2px}.oc-p{font-size:10px;font-weight:bold}.oc-n{font-size:11px;min-height:13px}';
// ICS forms: fill in, save as drafts, send to linked CommsUnits with delivery and read receipts, reply to an ICS 213, print.
const FORMS = {
  list:[], box:'in', cur:null, draft:null, loaded:false,
  async load(){ try { const r = await api('/api/forms'); this.list = r.list || []; this.me = r.me; this.myName = r.myName; this.loaded = true; } catch(e){ return; } this.render(); },
  label(f){ return formTag(f.type) + (FORMDEFS[f.type] ? ' ' + FORMDEFS[f.type].name : ''); },
  unread(){ return this.list.filter(f => f.dir === 'in' && !f.readAt).length; },
  badge(){ const n = this.unread(), b = $('#formBadge'); if (b) { b.textContent = n; b.classList.toggle('show', n > 0); } const i = $('#fmInN'); if (i) i.textContent = n ? n : ''; },
  onEvent(f){ const i = this.list.findIndex(x => x.id === f.id); if (i >= 0) this.list[i] = f; else { this.list.push(f); if (f.dir === 'in') toast(formTag(f.type) + ' from ' + (f.fromName || 'a linked station') + (f.subject ? ': ' + f.subject : '')); } this.render(); if (this.cur && this.cur.id === f.id && !this.draft) this.open(f.id, true); },
  onGone(id){ this.list = this.list.filter(x => x.id !== id); if (this.cur && this.cur.id === id) { this.cur = null; this.draft = null; this.pane(); } this.render(); },
  when(t){ if (!t) return ''; const d = new Date(t), today = d.toDateString() === new Date().toDateString(); return (today ? '' : d.toLocaleDateString([], {month:'short', day:'numeric'}) + ' ') + d.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}); },
  render(){
    this.badge();
    if (!$('#fmType').options.length) $('#fmType').innerHTML = [['ICS forms', 0], ['Nets and Washington State', 1]].map(([n, g]) => `<optgroup label="${n}">${FORMORDER().filter(k => (FORMDEFS[k].group || 0) === g).map(k => `<option value="${k}">${esc(formTag(k))} ${esc(FORMDEFS[k].name)}</option>`).join('')}</optgroup>`).join('');
    document.querySelectorAll('[data-fbox]').forEach(b => b.classList.toggle('on', b.dataset.fbox === this.box));
    this.list.forEach(f => INC.learn((f.data || {})[INC.key(f.type)], (FORMDEFS[f.type] || {}).msn && (f.data || {})[FORMDEFS[f.type].msn]));
    const items = this.list.filter(f => this.box === 'all' || f.dir === this.box).sort((a, b) => (b.ts || 0) - (a.ts || 0));
    const cur = INC.get(INC.cur), names = INC.l.map(x => x.name).sort((a, b) => a.localeCompare(b)), sel = $('#fmInc');
    if (document.activeElement !== sel) sel.innerHTML = `<option value="">No incident</option>${names.map(n => `<option value="${esc(n)}"${cur && cur.name === n ? ' selected' : ''}>${esc(INC.full(n))}</option>`).join('')}<option value="+">New incident…</option>`;
    $('#fmMsn').hidden = !(cur && cur.mission) && ADDRCFG.guess() !== 'WA'; $('#fmMsn').disabled = !cur; $('#fmMsn').textContent = cur && cur.mission ? 'Mission ' + cur.mission : 'Mission number…';
    // the groups: the incident chosen above first, then the one with the newest form
    const by = new Map(); if (cur) by.set(INC.id(cur.name), []); items.forEach(f => { const k = INC.id(INC.of(f)); if (!by.has(k)) by.set(k, []); by.get(k).push(f); });
    const seen = new Map($$('#fmList details').map(d => [d.dataset.inc, d.open])), one = f => `<button class="conv fitem${f.dir === 'in' && !f.readAt ? ' unread' : ''}${this.cur && this.cur.id === f.id ? ' on' : ''}" data-fid="${esc(f.id)}"><span class="ft">${esc(formTag(f.type))}</span> <b>${esc((f.subject && INC.id(INC.parse(f.subject).name) !== INC.id(INC.of(f)) && f.subject) || (FORMDEFS[f.type] || {}).name || '(no subject)')}</b>`
      + `<span class="svcname">${f.dir === 'in' ? 'From ' + esc(f.fromName) : f.dir === 'out' ? 'To ' + esc(f.toName) : 'Draft'} · ${this.when(f.ts)}</span>`
      + (f.dir === 'out' ? `<span class="svcname">${this.rcptShort(f)}</span>` : f.dir === 'in' && (f.replies || f.reply) ? '<span class="svcname">Replied</span>' : '') + '</button>';
    $('#fmList').innerHTML = [...by].filter(([, l]) => l.length).map(([k, l]) => `<details class="fgroup" data-inc="${esc(k)}"${(seen.has(k) ? seen.get(k) : !cur || k === INC.id(cur.name) || !k) || l.some(f => this.cur && this.cur.id === f.id) || l.some(f => f.dir === 'in' && !f.readAt) ? ' open' : ''}><summary>${k ? esc(INC.full(INC.of(l[0]))) : 'No incident'} <i>${l.length}</i></summary>${l.map(one).join('')}</details>`).join('')
      || `<div class="fempty" style="padding:18px">${{in:'No forms received yet.', out:'No forms sent yet.', draft:'No drafts.', all:'No forms yet.'}[this.box]}</div>`;
  },
  rcptShort(f){ const a = (f.acks || []).length, r = (f.reads || []).length, rp = (f.replies || []).length; return rp ? 'Replied' : r ? 'Read' + (f.to === '*' ? ' by ' + r : '') : a ? 'Delivered' + (f.to === '*' ? ' to ' + a : '') : 'Sent, not delivered yet'; },
  stations(){ try { return CHAT.stations(); } catch(e){ return []; } },
  newForm(type, from){
    const def = FORMDEFS[type]; if (!def) return;
    const d = {}; const now = new Date(), ds = localDay(now), ts = now.toTimeString().slice(0, 5), inc = INC.cur;
    if (inc) { d[INC.key(type)] = inc; INC.fill(type, d); }
    def.fields.forEach(f => { if (f.t === 'date' && /^(5|2df|3df)$/.test(f.k)) d[f.k] = ds; if (f.t === 'time' && f.k === '6') d[f.k] = ts; if (f.t === 'dt' && /^(2|4|7)$/.test(f.k)) d[f.k] = ds + ' ' + ts; });
    def.fields.filter(f => f.t === 'table' && f.pre).forEach(f => { d[f.k] = f.pre.map(p => Array.isArray(p) ? p.slice() : [p].concat(Array(f.cols.length - 1).fill(''))); });
    if (type === '309') d['4c'] = MY.call || ''; if (type === 'NETLOG') { d['3'] = MY.call || ''; d['2tf'] = ts; } if (type === 'EMD078') d.df = d.d1 = ds;
    if (from) Object.assign(d, JSON.parse(JSON.stringify(from)));
    this.cur = {id:null, type, dir:'draft', data:d}; this.draft = true; this.box = 'draft'; this.render(); this.pane();
  },
  async open(id, keep){
    const f = this.list.find(x => x.id === id); if (!f) return;
    this.cur = JSON.parse(JSON.stringify(f)); this.draft = f.dir === 'draft'; this.render(); this.pane();
    if (f.dir === 'in' && !f.readAt && !keep) try { const r = await api('/api/forms', {action:'read', id}); this.onEvent(r); } catch(e){ QUIET(e); }
  },
  // one field, editable or not
  field(f, data, edit, pre){
    if (f.t === 'head') return `<div class="fh">${esc(f.l)}</div>`;
    const v = data[f.k] != null ? data[f.k] : (f.t === 'table' ? [] : ''), lab = (f.n === '' ? '' : f.k.replace(/\D.*$/, '') + '. ') + f.l, id = (pre || 'ff') + '_' + f.k;
    const wrap = h => `<div class="ff" style="grid-column:span ${f.w || 6}"><span>${esc(lab)}</span>${h}</div>`;
    if (f.t === 'table') {
      const rows = Math.max(f.rows || 5, v.length + (edit ? 1 : 0)), body = [];
      for (let r = 0; r < rows; r++) { const row = v[r] || []; if (!edit && !row.some(x => x)) continue; body.push('<tr>' + (f.num ? `<td class="rn">${r + 1}</td>` : '') + f.cols.map((c, ci) => edit ? `<td><input data-tk="${f.k}" data-r="${r}" data-c="${ci}" value="${esc(row[ci] || '')}" aria-label="${esc(c)}, row ${r + 1}"></td>` : `<td><div class="rc">${esc(row[ci] || '')}</div></td>`).join('') + '</tr>'); }
      return wrap(`<div class="ftbl"><table>${this.widths(f)}<thead><tr>${f.num ? '<th class="rn">#</th>' : ''}${f.cols.map(c => `<th>${esc(c)}</th>`).join('')}</tr></thead><tbody>${body.join('') || `<tr><td colspan="${f.cols.length}"><div class="rc muted">Nothing entered.</div></td></tr>`}</tbody></table>${edit ? `<div class="rowbtns"><button class="btn sm ghost" type="button" data-addrows="${f.k}">Add 5 rows</button>${f.now != null ? `<button class="btn sm ghost" type="button" data-addnow="${f.k}">Add a line now</button>` : ''}${this.cur.type === '309' && f.k === '5' ? '<button class="btn sm ghost" type="button" id="fm309fill" title="Adds APRS messages, CommsUnit chat and ICS forms from the operational period (the last 12 hours if it\'s blank)">Add this station\'s traffic</button>' : ''}</div>` : ''}</div>`);
    }
    if (!edit) return wrap(f.t === 'check' ? `<div class="fchk">${f.opts.map(o => `<span>${(v || '').split('|').includes(o) ? '☒' : '☐'} ${esc(o)}</span>`).join('')}</div>` : `<div class="ro">${esc(v) || '&nbsp;'}</div>`);
    if (f.t === 'area') return wrap(`<textarea id="${id}" data-k="${f.k}" rows="${f.rows || 4}">${esc(v)}</textarea>`);
    if (f.t === 'check') return wrap(`<div class="fchk">${f.opts.map(o => `<label class="check"><input type="checkbox" data-ck="${f.k}" value="${esc(o)}"${(v || '').split('|').includes(o) ? ' checked' : ''}> ${esc(o)}</label>`).join('')}</div>`);
    const type = f.t === 'date' ? 'date' : f.t === 'time' ? 'time' : 'text', ph = f.t === 'dt' ? 'YYYY-MM-DD HH:MM' : '';
    return wrap(`<input id="${id}" data-k="${f.k}" type="${type}" value="${esc(v)}"${ph ? ` placeholder="${ph}"` : ''}>`);
  },
  widths(f){ return f.cw ? `<colgroup>${f.num ? '<col style="width:26px">' : ''}${f.cw.map(w => `<col style="width:${w}%">`).join('')}</colgroup>` : ''; },
  grid(fields, data, edit, pre){ return `<div class="fgrid">${fields.map(f => this.field(f, data, edit, pre)).join('')}</div>`; },
  pane(){
    const f = this.cur, p = $('#fmPane');
    if (!f) { p.innerHTML = '<div class="fempty">Choose a form on the left, or start a new one.</div>'; return; }
    const def = FORMDEFS[f.type]; if (!def) { p.innerHTML = `<div class="fempty">${esc(formTag(f.type))} isn't a form this version knows. Update CommsUnit to open it.</div>`; return; }
    const edit = f.dir === 'draft', st = this.stations();
    const status = f.dir === 'in' ? `From <b>${esc(f.fromName)}</b>${f.fromCall ? ' (' + esc(f.fromCall) + ')' : ''} · sent ${this.when(f.ts)}${f.to === '*' ? ' to everyone' : ''}`
      : f.dir === 'out' ? `To <b>${esc(f.toName)}</b> · sent ${this.when(f.ts)}` : 'Draft: only on this station until you send it';
    let rc = '';
    if (f.dir === 'out') { const a = f.acks || [], r = f.reads || []; rc = `<div class="frcpt">Delivered: <b>${a.length ? esc(a.join(', ')) : 'not yet'}</b> · Read: <b>${r.length ? esc(r.join(', ')) : 'not yet'}</b>${!a.length ? ' · A station that\'s offline gets it when it reconnects.' : ''}</div>`; }
    let reply = '';
    if (def.reply) {
      const rs = f.dir === 'out' ? (f.replies || []) : f.reply ? [{by:f.replyBy, at:f.replyAt, reply:f.reply}] : [];
      if (rs.length) reply = rs.map(x => `<div class="fsec">Reply from ${esc(x.by)} · ${this.when(x.at)}</div>` + this.grid(def.reply, x.reply || {}, false)).join('');
      else if (f.dir === 'in') { const now = new Date(); const rd = {'10n':this.myName || '', '10dt':localDay(now) + ' ' + now.toTimeString().slice(0, 5)}; reply = `<div class="fsec">Reply</div>` + this.grid(def.reply, rd, true, 'rp'); }
    }
    p.innerHTML = `<div class="fhead"><h2>${esc(def.title)}</h2><span class="st">${status}</span></div>${rc}<div class="fbody">${this.grid(def.fields, f.data || {}, edit)}${def.chart && !edit ? '<div class="fsec">Organization chart</div>' + orgChart((f.data || {})[def.chart]) : ''}${reply}</div>
      <div class="ffoot">${edit ? `<label class="small" style="display:flex;gap:6px;align-items:center">Send to <select id="fmTo"><option value="">Choose…</option><optgroup label="Linked CommsUnits"><option value="*">Everyone (every linked CommsUnit)</option>${st.map(s => `<option value="${esc(s.id)}">${esc(s.name)}${s.call ? ' (' + esc(s.call) + ')' : ''}${s.reach == null ? ' · not reachable now' : ''}</option>`).join('')}</optgroup><optgroup label="Winlink"><option value="wl:">Winlink: to callsigns or addresses…</option></optgroup></select></label><input id="fmWlTo" class="mono" placeholder="Callsigns or addresses, comma between" style="width:260px" hidden aria-label="Winlink: to"><button class="btn primary" id="fmSend" type="button">Send</button><button class="btn primary save" id="fmSave" type="button">Save draft</button>` : ''}
        ${f.dir === 'in' && def.reply && !f.reply ? '<button class="btn primary" id="fmReply" type="button">Send reply</button>' : ''}
        <span style="flex:1"></span><button class="btn ghost" id="fmPrint" type="button">Print</button>${!edit ? '<button class="btn ghost" id="fmCopy" type="button" title="Start a new draft with the same entries">Copy to a new form</button>' : ''}${f.id ? `<button class="btn ghost" id="fmDel" type="button">Delete</button>` : ''}</div>`;
    if (edit && f.to) $('#fmTo').value = f.to;
    if (edit) $('#fmTo').onchange = () => { const w = $('#fmTo').value === 'wl:'; $('#fmWlTo').hidden = !w; if (w) $('#fmWlTo').focus(); };
  },
  // read the editor back into data
  collect(){
    const d = {}, def = FORMDEFS[this.cur.type];
    $('#fmPane .fbody').querySelectorAll('[data-k]').forEach(el => { if (!el.id.startsWith('rp_')) d[el.dataset.k] = el.value; });
    def.fields.filter(f => f.t === 'check').forEach(f => { d[f.k] = [...document.querySelectorAll(`#fmPane [data-ck="${f.k}"]:checked`)].map(x => x.value).join('|'); });
    def.fields.filter(f => f.t === 'table').forEach(f => { const rows = []; document.querySelectorAll(`#fmPane [data-tk="${f.k}"]`).forEach(i => { const r = +i.dataset.r, c = +i.dataset.c; (rows[r] = rows[r] || Array(f.cols.length).fill(''))[c] = i.value; }); d[f.k] = rows.filter(r => r && r.some(x => x.trim())); });
    return INC.fill(this.cur.type, d);
  },
  // the open draft shows a mission number that came in after it was opened
  renamed(){ if (this.cur && this.draft) { this.cur.data = this.collect(); this.pane(); } },
  // 3.27: the form as plain text (anyone can read it, in any Winlink program), with the form itself attached so a
  // CommsUnit that receives it can open it as an ICS form
  text(type, d){
    const def = FORMDEFS[type], out = [def.title, '='.repeat(Math.min(60, def.title.length)), ''];
    const all = def.fields.concat(def.reply || []);
    all.forEach(fl => {
      if (fl.t === 'head') { out.push('', fl.l.toUpperCase()); return; }
      const v = d[fl.k], lab = (fl.n === '' ? '' : fl.k.replace(/\D.*$/, '') + '. ') + fl.l;
      if (fl.t === 'table') { const rows = (v || []).filter(r => (r || []).some(c => String(c || '').trim())); if (!rows.length) return; out.push(lab + ':'); out.push('  ' + fl.cols.join(' | ')); rows.forEach((r, n) => out.push('  ' + (fl.num ? (n + 1) + '. ' : '') + fl.cols.map((c, i) => (r[i] || '').toString().trim() || '-').join(' | '))); return; }
      const val = fl.t === 'check' ? (v || '').split('|').filter(Boolean).join(', ') : String(v || '').trim();
      if (!val) return;
      out.push(fl.t === 'area' || val.includes('\n') ? lab + ':\n  ' + val.replace(/\n/g, '\n  ') : lab + ': ' + val);
    });
    out.push('', '-- Sent from CommsUnit. The form is attached for CommsUnit stations.');
    return out.join('\n');
  },
  // 3.34: Winlink is one of the Send to choices. The form goes into the Winlink outbox, with the form attached for
  // CommsUnit stations, and out with the next session.
  async sendWinlink(d){
    const f = this.cur, def = FORMDEFS[f.type], to = $('#fmWlTo').value.trim();
    if (!to) { toast('Type who it goes to: callsigns, tactical addresses or email addresses.', true); $('#fmWlTo').focus(); return; }
    if (f.type === '213' && !(d['7'] || '').trim()) { toast('Type the message first.', true); return; }
    const json = JSON.stringify({commsunit:'ics-form', v:1, type:f.type, data:d});
    const b64 = btoa(unescape(encodeURIComponent(json)));
    const subj = (formTag(f.type) + ': ' + (this.subject(f.type, d) || def.name)).slice(0, 128);
    try {
      const r = await WLM.call('compose', {to, cc:'', subject:subj, body:this.text(f.type, d), replyTo:'', files:[{name:'CommsUnit-ICS' + f.type + '.json', b64}]});
      toast(r && r.review ? 'Sent to Net Control for review.' : 'In the Winlink outbox: it goes out with the next session.');
      try { const r2 = await api('/api/forms', {action:'save', id:f.id || '', type:f.type, subject:this.subject(f.type, d), data:d, to:''}); this.onEvent(r2); } catch(e){ toast('That form wasn\'t saved: ' + e.message, true); }
    } catch(e){ toast(e.message, true); }
  },
  toWinlink(){
    const f = this.cur; if (!f) return; const def = FORMDEFS[f.type]; const d = f.dir === 'draft' ? this.collect() : (f.data || {});
    const json = JSON.stringify({commsunit:'ics-form', v:1, type:f.type, data:d});
    const b64 = btoa(unescape(encodeURIComponent(json)));
    const subj = formTag(f.type) + ': ' + (this.subject(f.type, d) || def.name);
    go('winlink');
    setTimeout(() => WLM.startCompose({subject:subj.slice(0, 128), body:this.text(f.type, d), files:[{name:'CommsUnit-ICS' + f.type + '.json', b64}]}), 400);
  },
  subject(type, d){ const def = FORMDEFS[type]; let s = (d[def.subj] || '').trim(); if (type === '213') s = s || (d['7'] || '').trim().slice(0, 60); return s.slice(0, 120); },
  async save(send){
    const d = this.collect(), to = send ? $('#fmTo').value : '';
    if (send && !to) { toast('Choose who it goes to.', true); $('#fmTo').focus(); return; }
    if (send && to === 'wl:') return this.sendWinlink(d);
    if (this.cur.type === '213' && send && !(d['7'] || '').trim()) { toast('Type the message first.', true); return; }
    if (d[INC.key(this.cur.type)]) { INC.cur = d[INC.key(this.cur.type)]; INC.keep(); }
    try { const r = await api('/api/forms', {action:send ? 'send' : 'save', id:this.cur.id || '', type:this.cur.type, subject:this.subject(this.cur.type, d), data:d, to}); this.onEvent(r); this.box = send ? 'out' : 'draft'; this.open(r.id, true); toast(send ? 'Sent to ' + r.toName + '.' : 'Draft saved.'); }
    catch(e){ toast(e.message, true); }
  },
  async reply(){
    const r = {}; $('#fmPane').querySelectorAll('[id^="rp_"]').forEach(el => r[el.dataset.k] = el.value);
    if (!(r['9'] || '').trim()) { toast('Type the reply first.', true); return; }
    try { const f = await api('/api/forms', {action:'reply', id:this.cur.id, reply:r}); this.onEvent(f); toast('Reply sent to ' + f.fromName + '.'); } catch(e){ toast(e.message, true); }
  },
  addRows(k, n, line){
    const d = this.collect(); const f = FORMDEFS[this.cur.type].fields.find(x => x.k === k);
    if (line) d[k].push(line); this.cur.data = d; const save = f.rows; f.rows = Math.max(f.rows || 5, d[k].length + (n || 0)); this.pane(); f.rows = save;
  },
  // ICS 309: this station's own traffic in the operational period
  fill309(){
    const d = this.collect(), parse = s => { const m = /^(\d{4}-\d\d-\d\d)[ T](\d\d:\d\d)/.exec(s || ''); return m ? new Date(m[1] + 'T' + m[2]).getTime() : null; };
    const from = parse(d['2f']) || Date.now() - 12 * 3600e3, to = parse(d['2t']) || Date.now() + 60e3, me = MY.call || 'Me', rows = [];
    Object.values(MSG.convs || {}).forEach(c => { if (/^ans:/.test(c.call)) return; (c.items || []).forEach(it => { if (!it.ts || it.ts < from || it.ts > to) return; rows.push([it.ts, it.dir === 'out' ? me : (it.from || c.call), it.dir === 'out' ? (it.no || '') : '', it.dir === 'out' ? c.call : me, it.dir === 'in' ? (it.no || '') : '', it.text || '']); }); });
    (CHAT.list || []).forEach(e => { if (!e.ts || e.ts < from || e.ts > to) return; rows.push([e.ts, e.dir === 'out' ? me : (e.fromCall || e.fromName), '', e.dir === 'out' ? (e.to === '*' ? 'All stations' : e.toName) : me, '', 'Chat: ' + e.text]); });
    this.list.filter(f => f.dir !== 'draft' && f.ts >= from && f.ts <= to).forEach(f => rows.push([f.ts, f.dir === 'out' ? me : (f.fromCall || f.fromName), '', f.dir === 'out' ? f.toName : me, '', formTag(f.type) + ': ' + (f.subject || '')]));
    rows.sort((a, b) => a[0] - b[0]);
    const have = new Set((d['5'] || []).map(r => r.join('|')));
    const add = rows.map(r => [new Date(r[0]).toTimeString().slice(0, 5)].concat(r.slice(1).map(String))).filter(r => !have.has(r.join('|')));
    d['5'] = (d['5'] || []).concat(add); this.cur.data = d; const f = FORMDEFS['309'].fields.find(x => x.k === '5'), save = f.rows; f.rows = Math.max(15, d['5'].length + 2); this.pane(); f.rows = save;
    toast(add.length ? 'Added ' + add.length + ' entr' + (add.length === 1 ? 'y' : 'ies') + ' from this station.' : 'Nothing new in that operational period.');
  },
  // One form as printable HTML (the page body), FEMA-style boxes.
  printBody(f, data){
    const def = FORMDEFS[f.type];
    const cell = (fl, d) => { if (fl.t === 'head') return `<td colspan="6" class="h"><div class="l">${esc(fl.l)}</div></td>`; const v = d[fl.k], lab = (fl.n === '' ? '' : fl.k.replace(/\D.*$/, '') + '. ') + fl.l;
      if (fl.t === 'table') { const rows = (v || []).slice(); while (rows.length < (fl.rows || 5)) rows.push([]); return `<td colspan="${fl.w || 6}" class="t"><div class="l">${esc(lab)}</div><table class="in">${this.widths(fl)}<tr>${fl.num ? '<th>#</th>' : ''}${fl.cols.map(c => `<th>${esc(c)}</th>`).join('')}</tr>${rows.map((r, n) => '<tr>' + (fl.num ? `<td>${n + 1}</td>` : '') + fl.cols.map((c, i) => `<td>${esc(r[i] || '')}</td>`).join('') + '</tr>').join('')}</table></td>`; }
      const val = fl.t === 'check' ? fl.opts.map(o => ((v || '').split('|').includes(o) ? '☒ ' : '☐ ') + esc(o)).join('&nbsp;&nbsp; ') : esc(v || '');
      return `<td colspan="${fl.w || 6}"><div class="l">${esc(lab)}</div><div class="v${fl.t === 'area' ? ' a' : ''}">${val}</div></td>`; };
    const rowsOf = (fields, d) => { const out = []; let row = [], w = 0; fields.forEach(fl => { const fw = fl.w || 6; if (w + fw > 6) { out.push(row); row = []; w = 0; } row.push(cell(fl, d)); w += fw; }); if (row.length) out.push(row); return out.map(r => '<tr>' + r.join('') + '</tr>').join(''); };
    let rep = ''; if (def.reply) { const r = f.dir === 'out' ? ((f.replies || [])[0] || {}).reply : f.reply; rep = rowsOf(def.reply, r || {}); }
    return `<div class="page${def.land ? ' land' : ''}"><h1>${esc(def.title)}</h1><table class="f"><colgroup>${'<col>'.repeat(6)}</colgroup>${rowsOf(def.fields, data)}${rep}</table>${def.chart ? orgChart(data[def.chart]) : ''}
      <div class="foot"><span>${esc(formTag(f.type))}</span><span>${f.dir === 'in' ? 'Received from ' + esc(f.fromName) + ' ' + this.when(f.ts) : f.dir === 'out' ? 'Sent to ' + esc(f.toName) + ' ' + this.when(f.ts) : ''}</span><span>Printed from CommsUnit ${new Date().toLocaleString()}</span></div></div>`;
  },
  printWin(title, pages, land){
    const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><title>${esc(title)}</title><style>
      @page{size:letter ${land ? 'landscape' : 'portrait'};margin:0.5in}body{font:11px Arial,Helvetica,sans-serif;color:#000;margin:0}
      .page{page-break-after:always}.page:last-child{page-break-after:auto}
      h1{font-size:15px;margin:0 0 6px;text-transform:uppercase}table.f{width:100%;border-collapse:collapse;table-layout:fixed}table.f>tbody>tr>td{border:1px solid #000;vertical-align:top;padding:3px 5px}
      .l{font-size:9.5px;font-weight:bold}td.h{background:#eee}.v{min-height:15px;white-space:pre-wrap}.v.a{min-height:90px}
      table.in{width:100%;border-collapse:collapse;margin-top:3px}table.in th,table.in td{border:1px solid #000;padding:2px 3px;font-size:9.5px;height:14px;text-align:left;vertical-align:top}table.in th{background:#eee}
      .foot{margin-top:6px;font-size:9px;display:flex;justify-content:space-between}
      .cover h1{font-size:22px;margin:1.2in 0 10px}.cover .big{font-size:16px;margin:4px 0}.cover ol{font-size:13px;line-height:1.8}${OCHART_CSS}</style></head><body>
      ${pages.join('')}<script>window.onload=()=>setTimeout(()=>window.print(),200)<\/script></body></html>`;
    const w = window.open('', '_blank'); if (!w) { toast('Allow pop-ups for CommsUnit to print.', true); return; } w.document.write(html); w.document.close();
  },
  print(){
    const f = this.cur, def = FORMDEFS[f.type], data = this.draft ? this.collect() : f.data || {};
    this.printWin(def.title + (f.subject ? ' - ' + f.subject : ''), [this.printBody(f, data)], def.land);
  },
  // The Incident Action Plan: the newest ICS 202, 203, 204s, 205, 206 and 208 for one incident, with a cover page.
  async printIap(){
    const incs = [...new Map(this.list.map(f => INC.of(f)).filter(Boolean).map(n => [INC.id(n), n])).values()];
    let inc = INC.cur || incs[0] || '';
    inc = await ASK.text('Print the Incident Action Plan for which incident?' + (incs.length ? '\n\nIncidents in your forms: ' + incs.join(', ') : ''), inc);
    if (inc === null) return; inc = INC.parse(inc).name;
    const mine = this.list.filter(f => !inc || INC.id(INC.of(f)) === INC.id(inc)); inc = INC.full(inc);
    const newest = t => mine.filter(f => f.type === t).sort((a, b) => (b.ts || 0) - (a.ts || 0))[0];
    const parts = [];
    ['202', '203'].forEach(t => { const f = newest(t); if (f) parts.push(f); });
    const p204 = mine.filter(f => f.type === '204').sort((a, b) => ((a.data || {})['3'] || '').localeCompare((b.data || {})['3'] || '')), seen = new Set();
    p204.sort((a, b) => (b.ts || 0) - (a.ts || 0)).forEach(f => { const k = ((f.data || {})['3'] || '').trim().toLowerCase(); if (!seen.has(k)) { seen.add(k); parts.push(f); } });   // newest 204 per division/group
    ['205', '205A', '206', '207', '208'].forEach(t => { const f = newest(t); if (f) parts.push(f); });
    if (!parts.length) { toast('No ICS 202, 203, 204, 205, 206 or 208 found' + (inc ? ' for ' + inc : '') + '. Save or send them first.', true); return; }
    const d202 = (newest('202') || {}).data || {}, op = [d202['2df'], d202['2tf']].filter(Boolean).join(' ') + (d202['2dt'] || d202['2tt'] ? ' to ' + [d202['2dt'], d202['2tt']].filter(Boolean).join(' ') : '');
    const cover = `<div class="page cover"><h1>Incident Action Plan</h1><div class="big"><b>${esc(inc || 'Incident')}</b></div>${op ? `<div class="big">Operational Period: ${esc(op)}</div>` : ''}
      <ol>${parts.map(f => `<li>ICS ${esc(f.type)} ${esc(FORMDEFS[f.type].name)}${f.type === '204' && (f.data || {})['3'] ? ': ' + esc(f.data['3']) : ''}</li>`).join('')}</ol>
      <div class="foot"><span></span><span>Printed from CommsUnit ${new Date().toLocaleString()}</span></div></div>`;
    this.printWin('Incident Action Plan - ' + (inc || 'Incident'), [cover].concat(parts.map(f => this.printBody(f, f.data || {}))), false);
  }
};
// 3.72.0: a click in an empty time box of the net log puts in the time, as in Winlink's
$('#fmPane').addEventListener('click', e => { const i = e.target.closest('input[data-tk]'); if (!i || i.value || !FORMS.cur) return; const f = FORMDEFS[FORMS.cur.type].fields.find(x => x.k === i.dataset.tk); if (f && f.clk && f.clk.includes(+i.dataset.c)) i.value = new Date().toTimeString().slice(0, 5); });
$('#fmInc').onchange = e => { const v = e.target.value; e.target.blur(); if (v === '+') INC.add(); else { INC.cur = v; FORMS.render(); } };
$('#fmMsn').onclick = () => INC.number();
$('#fmNew').onclick = () => FORMS.newForm($('#fmType').value);
$('#fmIap').onclick = () => FORMS.printIap();
{ const st = document.createElement('style'); st.textContent = OCHART_CSS.replace(/#888/g, 'var(--line2)') + '.fbody .ochart{overflow-x:auto}'; document.head.appendChild(st); }
/* ------------------------------------------------ Winlink mail (3.23): Pat does the sessions; with a Net Control, its mailbox is shared */
function wlEvery(cur){ const l = [0, 5, 10, 15, 30, 60, 120]; if (cur > 0 && !l.includes(cur)) l.push(cur); return l.sort((a, b) => a - b).map(m => `<option value="${m}"${m === cur ? ' selected' : ''}>${m ? m + ' minutes' : 'Only when I click'}</option>`).join(''); }

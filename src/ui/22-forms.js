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
// 3.72.1: times on the ICS forms are 24-hour, whatever Windows or App behavior say. Typing 1930, 930 or 7:30 pm gives 19:30.
const T24 = {
  at(d){ return String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0'); },
  hm(h, m, ap){ h = +h; m = +(m || 0); if (ap) { if (h < 1 || h > 12) return null; h = h % 12 + (/p/i.test(ap) ? 12 : 0); } return h < 24 && m < 60 ? String(h).padStart(2, '0') + ':' + String(m).padStart(2, '0') : null; },
  AP:/\b(\d{1,2})(?::?([0-5]\d))?\s*([ap])\.?m\b\.?/gi,
  one(s){   // a box or column that holds only a time; null when it isn't one
    const v = s.trim(), a = /^(\d{1,2})(?::?(\d\d))?\s*([ap])\.?(?:m\.?)?$/i.exec(v), b = /^(\d{1,2}):?(\d\d)$/.exec(v) || /^(\d{1,2})$/.exec(v);
    return a ? this.hm(a[1], a[2], a[3]) : b ? this.hm(b[1], b[2]) : null;
  },
  within(s){   // a date and time, or a time among other words: only what's clearly a time changes. 20261226133150 is a date and time too
    s = s.replace(/^\s*(20\d\d)(\d\d)(\d\d)[ T]?([01]\d|2[0-3])([0-5]\d)([0-5]\d)?\s*$/, '$1-$2-$3 $4:$5');
    return s.replace(this.AP, (x, h, m, ap) => this.hm(h, m, ap) || x).replace(/^(\s*\d{4}-\d\d-\d\d)[ T]+(\d{1,2}):?(\d\d)\s*$/, (x, d, h, m) => { const v = this.hm(h, m); return v ? d + ' ' + v : x; });
  },
  ONLY:/^(Time|Time In|Time Out|Start Time|Check in|Check out)$/, SOME:/\bTime\b|^ETA$/, NOT:/^Travel Time/
};
const FORMORDER = () => Object.keys(FORMDEFS).sort((a, b) => (parseInt(a) || 1e6) - (parseInt(b) || 1e6) || a.localeCompare(b));
// 3.72.0: incidents. Forms are kept together by their incident name. An incident may have a state mission number (Washington's
// Emergency Management Division gives one), which goes after the name on every form: "Windstorm, Mission 26-1234". It often
// comes hours after the first form, so a draft gets it the next time it's saved, printed or sent; a sent form stays as it was.
const INC = {
  l:[],
  load(){ try { const v = JSON.parse(localStorage.getItem('dws.incidents') || '[]'); if (Array.isArray(v)) this.l = v.filter(x => x && x.name); } catch(e){ QUIET(e); } },
  keep(){ const j = JSON.stringify(this.l.slice(0, 200)); try { localStorage.setItem('dws.incidents', j); } catch(e){ QUIET(e); } if (this.sent !== j) { this.sent = j; api('/api/settings', {formInc:j}).catch(() => {}); } },
  sync(j){ this.sent = j || ''; try { const v = JSON.parse(j || '[]'); if (Array.isArray(v) && v.length) { const ids = new Set(v.filter(x => x && x.name).map(x => this.id(x.name))); this.l = v.filter(x => x && x.name).concat(this.l.filter(x => !ids.has(this.id(x.name)))); } } catch(e){ QUIET(e); } if (this.l.length) this.keep(); FORMS.render(); },
  // 3.73.0: one operational period for the incident, {df, tf, dt, tt}. Which boxes hold it on this form; a net log and the EMD-078 have times of their own.
  boxes(type){
    const def = FORMDEFS[type]; if (!def || type === 'NETLOG' || type === 'EMD078' || type === '209') return null; const has = k => def.fields.some(f => f.k === k);
    if (has('2df')) return {df:'2df', dt:'2dt', tf:'2tf', tt:'2tt'}; if (has('3df')) return {df:'3df', dt:'3dt', tf:'3tf', tt:'3tt'};
    if (type === '215' || type === '215A') return {f:'4f', t:'4t'}; if (type === '309' || type === '230CG') return {f:'2f', t:'2t'}; return type === '208HM' ? {one:'3'} : null;
  },
  perText(p){ return p ? [p.df, p.tf].filter(Boolean).join(' ') + ' to ' + [p.dt, p.tt].filter(Boolean).join(' ') : ''; },
  perPut(type, p, d){ const b = this.boxes(type); if (!b || !p) return; if (b.one) d[b.one] = this.perText(p); else if (b.f) { d[b.f] = [p.df, p.tf].filter(Boolean).join(' '); d[b.t] = [p.dt, p.tt].filter(Boolean).join(' '); } else ['df', 'dt', 'tf', 'tt'].forEach(k => { d[b[k]] = p[k] || ''; }); },
  perGet(type, d){ const b = this.boxes(type); if (!b || b.one) return null; const v = b.f ? [[...(d[b.f] || '').split(' '), ''], [...(d[b.t] || '').split(' '), '']] : null, p = v ? {df:v[0][0], tf:v[0][1], dt:v[1][0], tt:v[1][1]} : {df:d[b.df], tf:d[b.tf], dt:d[b.dt], tt:d[b.tt]}; Object.keys(p).forEach(k => { p[k] = (p[k] || '').trim(); }); return p; },
  same(a, b){ return !!a && !!b && ['df', 'tf', 'dt', 'tt'].every(k => (a[k] || '') === (b[k] || '')); },
  // a draft takes the incident's period unless it was given one of its own
  perFill(type, d, fresh){
    const x = this.get((d[this.key(type)] || '')), p = x && x.per; if (!p) return; const mine = this.perGet(type, d), empty = !mine || !(mine.tf || mine.dt || mine.tt);
    if (fresh || empty || (x.perWas || []).some(w => this.same(w, mine))) this.perPut(type, p, d);
  },
  setPer(x, p, next, quiet){ if (x.per && !next && !this.same(x.per, p)) x.perWas = (x.perWas || []).concat(x.per).slice(-10); x.per = p; x.perWas = (x.perWas || []).filter(w => !this.same(w, p)); this.keep(); if (!next) this.perDrafts(x); FORMS.render(); if (!quiet) FORMS.renamed(); },
  // drafts are saved with it right away, so they keep it when the next period starts
  async perDrafts(x){
    for (const f of this.forms(x.name).filter(f => f.dir === 'draft' && this.boxes(f.type))) {
      const d = JSON.parse(JSON.stringify(f.data || {})), was = JSON.stringify(d); this.perFill(f.type, d); if (JSON.stringify(d) === was) continue; f.data = d;
      try { FORMS.onEvent(await api('/api/forms', {action:'save', id:f.id, type:f.type, subject:f.subject, data:d, to:''})); } catch(e){ toast(e.message, true); return; }
    }
  },
  perBox(open){
    const b = $('#fmPerBox'), x = this.get(this.cur); b.hidden = !open; $('#fmPer').setAttribute('aria-expanded', String(!!open)); if (!open) return; if (!x) { b.hidden = true; toast('Choose or add an incident first.', true); return; } const p = x.per || {df:localDay(new Date())};
    b.innerHTML = `<span>From</span><input type="date" id="fpDf" aria-label="From, date" value="${esc(p.df || '')}"><input type="text" id="fpTf" aria-label="From, time" placeholder="HH:MM" value="${esc(p.tf || '')}"><span>To</span><input type="date" id="fpDt" aria-label="To, date" value="${esc(p.dt || '')}"><input type="text" id="fpTt" aria-label="To, time" placeholder="HH:MM" value="${esc(p.tt || '')}"><div class="fb"><button class="btn sm primary" type="button" id="fpSave">Use on every form</button>${x.per && x.per.dt && x.per.tt ? '<button class="btn sm ghost" type="button" id="fpNext" title="The next period, as long as this one. Forms you already have keep theirs.">Next period</button>' : ''}<button class="btn sm ghost" type="button" id="fpNo">Close</button></div><span style="grid-column:1/-1" class="muted">Goes on new forms and your drafts. Sent forms and net logs keep their own times.</span>`;
  },
  perSave(){
    const x = this.get(this.cur), tm = id => { const v = $(id).value.trim(); return v ? T24.one(v) : ''; }, p = {df:$('#fpDf').value, tf:tm('#fpTf'), dt:$('#fpDt').value, tt:tm('#fpTt')};
    if (p.tf === null || p.tt === null) { toast('That isn\'t a time. Use 24-hour time, like 18:00.', true); return; } if (p.df && p.dt && p.df + ' ' + p.tf > p.dt + ' ' + p.tt) { toast('The period ends before it starts.', true); return; }
    this.setPer(x, p); this.perBox(false); toast('Forms for ' + x.name + ' now say ' + this.perText(p) + '.');
  },
  perNext(){
    const x = this.get(this.cur), p = x.per, at = (d, t) => new Date(d + 'T' + (t || '00:00')).getTime(), a = at(p.df, p.tf), b = at(p.dt, p.tt); if (!(b > a)) { toast('This period needs a start and an end first.', true); return; } const e = new Date(b + (b - a));
    this.setPer(x, {df:p.dt, tf:p.tt, dt:localDay(e), tt:T24.at(e)}, true); this.perBox(true); toast('Next period: ' + this.perText(x.per) + '. Forms you already have keep theirs.');
  },
  forms(name){ return FORMS.list.filter(f => this.id(this.of(f)) === this.id(name)); },
  async remove(){
    const x = this.get(this.cur); if (!x) { toast('Choose an incident first.', true); return; } const l = this.forms(x.name), n = l.length, out = l.filter(f => /^(out|review)$/.test(f.wlBox || '')).length;
    if (n && !await ASK.yes('Delete ' + this.full(x.name) + ' and its ' + n + ' form' + (n === 1 ? '' : 's') + '?\n\nThey go from this station for good. Copies already sent stay where they are.' + (out ? ' ' + out + ' still waiting in the Winlink Outbox will go out.' : '') + ' To keep a copy, use Package first.', 'Delete')) return;
    try { if (n) await api('/api/forms', {action:'deleteAll', ids:l.map(f => f.id)}); } catch(e){ toast(e.message, true); return; }
    FORMS.list = FORMS.list.filter(f => !l.includes(f)); this.l = this.l.filter(y => y !== x); this.cur = ''; this.keep(); if (FORMS.cur && FORMS.draft && !FORMS.cur.id) { FORMS.cur = null; FORMS.draft = null; } if (!FORMS.cur || l.some(f => f.id === FORMS.cur.id)) FORMS.blank(); FORMS.render(); toast(x.name + ' is gone' + (n ? ', with ' + n + ' form' + (n === 1 ? '' : 's') : '') + '.');
  },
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
    this.perFill(type, d);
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
  onEvent(f){ const i = this.list.findIndex(x => x.id === f.id); if (i >= 0) this.list[i] = f; else { this.list.push(f); if (f.dir === 'in' && !f.via) toast(this.tag(f) + ' from ' + (f.fromName || 'a linked station') + (f.subject ? ': ' + f.subject : '')); } this.render(); setTimeout(() => ICAL.render(), 0); if (this.cur && this.cur.id === f.id && !this.draft) this.open(f.id, true); },
  onGone(id){ this.list = this.list.filter(x => x.id !== id); setTimeout(() => ICAL.render(), 0); if (this.cur && this.cur.id === id) { this.cur = null; this.draft = null; this.pane(); } this.render(); },
  when(t){ if (!t) return ''; const d = new Date(t), today = d.toDateString() === new Date().toDateString(); return (today ? '' : d.toLocaleDateString([], {month:'short', day:'numeric'}) + ' ') + T24.at(d); },
  render(){
    this.badge();
    document.querySelectorAll('[data-fbox]').forEach(b => b.classList.toggle('on', b.dataset.fbox === this.box));
    this.list.forEach(f => INC.learn((f.data || {})[INC.key(f.type)], (FORMDEFS[f.type] || {}).msn && (f.data || {})[FORMDEFS[f.type].msn]));
    const items = this.list.filter(f => f.dir !== 'cal' && (this.box === 'all' || f.dir === this.box)).sort((a, b) => (b.ts || 0) - (a.ts || 0));
    const cur = INC.get(INC.cur), names = INC.l.map(x => x.name).sort((a, b) => a.localeCompare(b)), sel = $('#fmInc');
    if (document.activeElement !== sel) sel.innerHTML = `<option value="">No incident</option>${names.map(n => `<option value="${esc(n)}"${cur && cur.name === n ? ' selected' : ''}>${esc(INC.full(n))}</option>`).join('')}<option value="+">New incident…</option>`;
    $('#fmMsn').hidden = !(cur && cur.mission) && ADDRCFG.guess() !== 'WA'; $('#fmMsn').disabled = !cur; $('#fmMsn').textContent = cur && cur.mission ? 'Mission ' + cur.mission : 'Mission…'; $('#fmPer').disabled = $('#fmPkg').disabled = $('#fmIncDel').disabled = !cur; $('#fmPer').textContent = cur && cur.per && (cur.per.tf || cur.per.dt) ? 'Period ' + [[cur.per.df, cur.per.tf], [cur.per.dt === cur.per.df ? '' : cur.per.dt, cur.per.tt]].map(([d, h]) => [(d || '').slice(5), h].filter(Boolean).join(' ')).filter(Boolean).join(' to ') : 'Period…';
    // the groups: the incident chosen above first, then the one with the newest form
    const by = new Map(); if (cur) by.set(INC.id(cur.name), []); items.forEach(f => { const k = INC.id(INC.of(f)); if (!by.has(k)) by.set(k, []); by.get(k).push(f); });
    const seen = new Map($$('#fmList details').map(d => [d.dataset.inc, d.open])), one = f => `<div class="fitemrow"><button class="conv fitem${f.dir === 'in' && !f.readAt ? ' unread' : ''}${this.cur && this.cur.id === f.id ? ' on' : ''}" data-fid="${esc(f.id)}"><span class="ft">${esc(this.tag(f))}</span> <b>${esc((f.subject && INC.id(INC.parse(f.subject).name) !== INC.id(INC.of(f)) && f.subject) || (FORMDEFS[f.type] || {}).name || (f.data || {}).name || '(no subject)')}</b>`
      + `<span class="svcname">${f.dir === 'in' ? 'From ' + esc(f.fromName) : f.dir === 'out' ? 'To ' + esc(f.toName) : 'Draft'} · ${this.when(f.ts)}</span>`
      + (f.dir === 'out' ? `<span class="svcname">${this.rcptShort(f)}</span>` : f.dir === 'in' && (f.replies || f.reply) ? '<span class="svcname">Replied</span>' : '') + '</button>' + (f.dir === 'draft' ? `<button class="fdel" type="button" data-fdel="${esc(f.id)}" title="Delete this draft" aria-label="Delete this draft">✕</button>` : '') + '</div>';
    $('#fmList').innerHTML = [...by].filter(([, l]) => l.length).map(([k, l]) => `<details class="fgroup" data-inc="${esc(k)}"${(seen.has(k) ? seen.get(k) : !cur || k === INC.id(cur.name) || !k) || l.some(f => this.cur && this.cur.id === f.id) || l.some(f => f.dir === 'in' && !f.readAt) ? ' open' : ''}><summary>${k ? esc(INC.full(INC.of(l[0]))) : 'No incident'} <i>${l.length}</i></summary>${l.map(one).join('')}</details>`).join('')
      || `<div class="fempty" style="padding:18px">${{in:'No forms received yet.', out:'No forms sent yet.', draft:'No drafts.', all:'No forms yet.'}[this.box]}</div>`;
  },
  tag(f){ return f.type === 'WINLNK' ? 'Winlink' : formTag(f.type); },
  wlSay(f){ return {out:'In the Winlink Outbox', review:'Waiting for the Control Station\'s review', sent:'Sent by Winlink ' + this.when(f.wlAt), withdrawn:'Withdrawn, not sent'}[f.wlBox] || 'By Winlink'; },
  rcptShort(f){ if (f.via === 'sh') return f.shState === 'sent' ? 'Sent on SHARES' : f.shState === 'sending' ? 'Going out on SHARES' : 'Waiting for the SHARES Control Station'; if (f.wlMid) return this.wlSay(f) + ((f.replies || []).length ? ', replied' : ''); const a = (f.acks || []).length, r = (f.reads || []).length, rp = (f.replies || []).length; return rp ? 'Replied' : r ? 'Read' + (f.to === '*' ? ' by ' + r : '') : a ? 'Delivered' + (f.to === '*' ? ' to ' + a : '') : 'Sent, not delivered yet'; },
  stations(){ try { return CHAT.stations(); } catch(e){ return []; } },
  newForm(type, from){
    const def = FORMDEFS[type]; if (!def) return; WLF.drop();
    const d = {}; const now = new Date(), ds = localDay(now), ts = now.toTimeString().slice(0, 5), inc = INC.cur;
    if (inc) { d[INC.key(type)] = inc; INC.fill(type, d); }
    def.fields.forEach(f => { if (f.t === 'date' && /^(5|2df|3df)$/.test(f.k)) d[f.k] = ds; if (f.t === 'time' && f.k === '6') d[f.k] = ts; if (f.t === 'dt' && /^(2|4|7)$/.test(f.k)) d[f.k] = ds + ' ' + ts; });
    def.fields.filter(f => f.t === 'table' && f.pre).forEach(f => { d[f.k] = f.pre.map(p => Array.isArray(p) ? p.slice() : [p].concat(Array(f.cols.length - 1).fill(''))); });
    if (type === '309') d['4c'] = MY.call || ''; if (type === 'NETLOG') { d['3'] = MY.call || ''; d['2tf'] = ts; } if (type === 'EMD078') d.df = d.d1 = ds; if (inc) INC.perFill(type, d, true);
    if (from) Object.assign(d, JSON.parse(JSON.stringify(from))); this.signed(type, def, d);
    this.asWas = null; this.cur = {id:null, type, dir:'draft', data:d}; this.draft = true; this.box = 'draft'; this.render(); this.pane();
  },
  // 3.78.0: a new form is prepared by whoever is signed in. A box meant for a certain position is filled only for that position.
  signed(type, def, d){
    const o = OPR.op; if (!o) return; const pos = (o.pos || '').toLowerCase();
    def.fields.forEach((f, i) => {
      const m = /^\d+\. Prepared by(?: \((.+)\))?: Name$/i.exec(f.l || ''); if (!m || (m[1] && m[1].toLowerCase() !== pos)) return; d[f.k] = o.name; const p = def.fields[i + 1]; if (p && /^Position/.test(p.l || '')) d[p.k] = o.pos;
    });
    if (type === '214') { d['3'] = o.name; d['4'] = o.pos; } if (type === '309') { d['6'] = o.name + ', ' + o.pos; if (o.kind === 'radio') d['4n'] = o.name; }
  },
  async open(id, keep){
    const f = this.list.find(x => x.id === id); if (!f) return; WLF.drop(); if (f.type === 'WINLNK' && (f.data || {}).xml && !keep) { this.cur = null; this.draft = null; this.render(); try { await WLF.show(f); return; } catch(e){ QUIET(e); } }
    this.asWas = null; this.cur = JSON.parse(JSON.stringify(f)); this.draft = f.dir === 'draft'; if (this.draft) INC.fill(f.type, this.cur.data = this.cur.data || {}); this.render(); this.pane();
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
    const type = f.t === 'date' ? 'date' : 'text', ph = f.t === 'dt' ? 'YYYY-MM-DD HH:MM' : f.t === 'time' ? 'HH:MM' : '';
    const inp = `<input id="${id}" data-k="${f.k}" type="${type}" value="${esc(v)}"${ph ? ` placeholder="${ph}"` : ''}>`;
    return wrap(f.t === 'dt' ? `<div class="fdt">${inp}<button class="btn sm ghost" type="button" data-now="${id}" title="Put in the date and time now">Now</button></div>` : inp);
  },
  widths(f){ return f.cw ? `<colgroup>${f.num ? '<col style="width:26px">' : ''}${f.cw.map(w => `<col style="width:${w}%">`).join('')}</colgroup>` : ''; },
  grid(fields, data, edit, pre){ return `<div class="fgrid">${fields.map(f => this.field(f, data, edit, pre)).join('')}</div>`; },
  pane(){
    const f = this.cur, p = $('#fmPane');
    if (!f) { FMPICK.show(); return; } p.classList.remove('wide'); FMPICK.on = false;
    if (f.type === 'WINLNK') { p.innerHTML = `<div class="fhead"><h2>${esc((f.data || {}).name || 'Winlink form')}</h2><span class="st">${f.dir === 'in' ? 'From <b>' + esc(f.fromName) : 'To <b>' + esc(f.toName)}</b> · ${this.when(f.ts)}</span></div>${this.wlBar(f)}<div class="fbody"><div class="ro" style="white-space:pre-wrap">${esc((f.data || {}).body || '')}</div></div><div class="ffoot"><span style="flex:1"></span><button class="btn ghost" id="fmPrint" type="button">Print</button><button class="btn ghost" id="fmDel" type="button">Delete</button><button class="btn" id="fmCancel" type="button">Close</button></div>`; return; }
    const def = FORMDEFS[f.type]; if (!def) { p.innerHTML = `<div class="fempty">${esc(formTag(f.type))} isn't a form this version knows. Update CommsUnit to open it.</div>`; return; }
    const edit = f.dir === 'draft', st = this.stations();
    const status = f.dir === 'cal' ? `From <b>${esc(f.fromName)}</b> to <b>${esc(f.toName)}</b> · sent ${this.when(f.ts)}, kept here for the incident's calendar` : f.dir === 'in' ? `From <b>${esc(f.fromName)}</b>${f.fromCall ? ' (' + esc(f.fromCall) + ')' : ''} · sent ${this.when(f.ts)}${f.to === '*' ? ' to everyone' : ''}`
      : f.dir === 'out' ? `To <b>${esc(f.toName)}</b> · sent ${this.when(f.ts)}` : (+f.ver > 1 ? `Version ${+f.ver}: ` : 'Draft: ') + 'only on this station until you send it';
    let rc = '';
    if (f.via === 'sh') rc = SHR.bar(f); else if (f.dir === 'draft' && f.shNote) rc = `<div class="fwl bad"><span>Sent back by the SHARES Control Station: <b>${esc(f.shNote)}</b></span></div>`; else if (f.wlMid || f.via === 'wl') rc = this.wlBar(f); else if (f.dir === 'out') { const a = f.acks || [], r = f.reads || []; rc = `<div class="frcpt">Delivered: <b>${a.length ? esc(a.join(', ')) : 'not yet'}</b> · Read: <b>${r.length ? esc(r.join(', ')) : 'not yet'}</b>${!a.length ? ' · A station that\'s offline gets it when it reconnects.' : ''}</div>`; }
    let reply = '';
    if (def.reply) {
      const rs = f.dir === 'out' ? (f.replies || []) : f.reply ? [{by:f.replyBy, at:f.replyAt, reply:f.reply}] : [];
      if (rs.length) reply = rs.map(x => `<div class="fsec">Reply from ${esc(x.by)} · ${this.when(x.at)}</div>` + this.grid(def.reply, x.reply || {}, false)).join('');
      else if (f.dir === 'in') { const now = new Date(); const rd = {'10n':this.myName || '', '10dt':localDay(now) + ' ' + now.toTimeString().slice(0, 5)}; reply = `<div class="fsec">Reply</div>` + this.grid(def.reply, rd, true, 'rp'); }
    }
    p.innerHTML = `<div class="fhead"><h2>${esc(def.title)}</h2><span class="st">${status}</span></div>${rc}<div class="fbody">${this.grid(def.fields, f.data || {}, edit)}${def.chart && !edit ? '<div class="fsec">Organization chart</div>' + orgChart((f.data || {})[def.chart]) : ''}${reply}</div>
      <div class="ffoot">${edit ? `<label class="small" style="display:flex;gap:6px;align-items:center">Send to <select id="fmTo"><option value="">Choose…</option><optgroup label="Linked CommsUnits"><option value="*">Everyone (every linked CommsUnit)</option>${st.map(s => `<option value="${esc(s.id)}">${esc(s.name)}${s.call ? ' (' + esc(s.call) + ')' : ''}${s.reach == null ? ' · not reachable now' : ''}</option>`).join('')}</optgroup>${SHR.options()}<optgroup label="Winlink"><option value="wl:">Winlink: to callsigns or addresses…</option></optgroup></select></label><input id="fmWlTo" class="mono" placeholder="Callsigns or addresses, comma between" style="width:240px" hidden aria-label="Winlink: to"><button class="btn primary" id="fmSend" type="button">Send</button><button class="btn primary save" id="fmSave" type="button">Save draft</button>` : ''}
        ${f.dir === 'in' && def.reply && !f.reply ? '<button class="btn primary" id="fmReply" type="button">Send reply</button>' : ''}
        <span style="flex:1"></span><button class="btn ghost" id="fmPrint" type="button">Print</button>${!edit ? '<button class="btn ghost" id="fmCopy" type="button" title="Start a new draft with the same entries">Copy to a new form</button>' : ''}${f.id ? `<button class="btn ghost" id="fmDel" type="button">Delete</button>` : ''}<button class="btn" id="fmCancel" type="button">${edit ? 'Cancel' : 'Close'}</button>${edit ? `<div class="fwlnote" id="fmWlNote" hidden>${WLX.has(f.type) ? 'Winlink Express opens this one as a form.' : 'Winlink has no form like this one. Another CommsUnit opens it as a form; everyone else gets it as text.'}</div>` : ''}</div>`;
    if (edit && f.to) $('#fmTo').value = f.to;
    if (edit && this.asWas == null) this.asWas = JSON.stringify(this.collect());
    if (edit) $('#fmTo').onchange = () => { $('#fmSend').textContent = /^sh:/.test($('#fmTo').value) ? 'Hand it to the SHARES Control Station' : 'Send'; const w = $('#fmTo').value === 'wl:', h = $('#fmPane .ffoot').offsetHeight; $('#fmWlTo').hidden = !w; $('#fmWlNote').hidden = !w; p.scrollTop += $('#fmPane .ffoot').offsetHeight - h; if (w) $('#fmWlTo').focus({preventScroll:true}); };   // the taller row doesn't cover the last boxes
  },
  // 3.74.0: Cancel, or Close on a form that can't be changed
  async cancel(){ if (this.cur && this.draft && JSON.stringify(this.collect()) !== this.asWas && !await ASK.yes(this.cur.id ? 'Close without saving? What you changed since the last save is lost.' : 'Close without saving? What you filled in is lost.', 'Close without saving')) return; this.blank(); },
  blank(){ this.cur = null; this.draft = null; this.pane(); this.render(); },
  // what became of a form that went by Winlink, with what to do next
  wlBar(f){
    if (f.dir === 'in') return `<div class="frcpt">Came by ${f.via === 'pkg' ? 'a package' : 'Winlink'}. ${(f.data || {})._more ? `Winlink's form has more on it than fits here (${esc((f.data || {})._more)}). ` : ''}${(f.data || {})._xml ? '<button class="btn sm ghost" type="button" data-wlown>See Winlink\'s layout</button>' : ''}</div>`;
    const s = WLM.st || {}, si = WLM.sessInfo ? WLM.sessInfo() : null, wait = f.wlBox === 'out', err = wait && !s.busy && si && si.err && (s.lastRun || 0) >= f.ts ? si.err : '', pw = /password/i.test(err);
    if (f.wlBox === 'sent') return `<div class="fwl ok"><span>Sent by Winlink to <b>${esc(f.toName)}</b> · ${this.when(f.wlAt)}</span></div>`;
    if (f.wlBox === 'review') return `<div class="fwl"><span>Waiting for the Control Station's review. It goes out after that.</span></div>`;
    if (!wait) return `<div class="fwl"><span>${esc(this.wlSay(f))}</span></div>`;
    const next = s.busy ? 'A Winlink session is running.' : err ? '' : s.remote ? 'It goes out with the Control Station\'s next session.' : s.auto && !s.timerNo ? 'It goes out by itself, within ' + (WLM.viaPath() ? 'the next connection' : 'a minute or so') + '.' : 'It waits until you connect.';
    return `<div class="fwl${err ? ' bad' : ''}"><span>In the Winlink Outbox, to <b>${esc(f.toName)}</b>. ${err ? 'It hasn\'t gone out: ' + esc(err) : next}</span>${pw ? '<button class="btn sm primary" type="button" data-wlpw>Fix the password</button>' : ''}${s.busy || s.remote ? '' : `<button class="btn sm${pw ? '' : ' primary'}" type="button" data-wlnow>${err ? 'Try again' : 'Send now'}</button>`}<button class="btn sm ghost" type="button" data-wlback2 title="Takes it out of the Outbox. It's a draft again.">Take it back</button></div>`;
  },
  // asks the mailbox where the messages of the forms still waiting are now
  async wlCheck(){
    const l = this.list.filter(f => f.dir === 'out' && f.wlMid && /^(out|review)$/.test(f.wlBox || '')); if (!l.length || this.asking) return; this.asking = true;
    try { const r = await WLM.call('where', {mids:l.map(f => f.wlMid)}) || {}; for (const f of l) { const x = r[f.wlMid], box = x ? x.box : 'gone'; if (box !== f.wlBox) this.onEvent(await api('/api/forms', {action:'wlstate', id:f.id, box, at:x ? x.at : 0})); } } catch(e){ QUIET(e); } this.asking = false;
    this.wlRedraw();
  },
  wlRedraw(){ const b = $('#fmPane .fwl'), f = this.cur && this.list.find(x => x.id === this.cur.id); if (b && f && f.wlMid && f.dir === 'out') { this.cur.wlBox = f.wlBox; this.cur.wlAt = f.wlAt; b.outerHTML = this.wlBar(f); } },
  async undoDelete(f){ try { const r = f.dir === 'draft' ? await api('/api/forms', {action:'save', id:f.id, type:f.type, subject:f.subject, data:f.data, to:''}) : null; if (r) { this.onEvent(r); toast('Your draft is back.'); } } catch(e){ toast(e.message, true); } },
  async dropDraft(id){ const f = this.list.find(x => x.id === id); if (!f) return; try { await api('/api/forms', {action:'delete', id}); this.onGone(id); toastUndo('Draft deleted.', () => this.undoDelete(f)); } catch(e){ toast(e.message, true); } },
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
  // The message for Winlink: Winlink's own attachment when it has this form too, and CommsUnit's when it doesn't or when
  // something here has no box there. The date and time in the subject tells an updated form from the one before.
  async wlMessage(type, d, reply){
    const def = FORMDEFS[type], now = new Date(), files = []; let left = [];
    if (WLX.has(type)) { const p = WLX.pack(type, d, reply); left = p.left; files.push(await api('/api/wlforms', {action:'pack', display:p.display, reply:p.reply, vars:p.vars})); }
    if (!files.length || left.length) files.push({name:'CommsUnit-ICS' + type + '.json', b64:btoa(unescape(encodeURIComponent(JSON.stringify({commsunit:'ics-form', v:1, type, data:d}))))});
    const stamp = ', ' + localDay(now) + ' ' + T24.at(now);
    return {subject:(formTag(type) + ': ' + (this.subject(type, d) || def.name)).slice(0, 128 - stamp.length) + stamp, body:this.text(type, reply ? Object.assign({}, d, reply) : d), files, left};
  },
  async sendWinlink(d){
    const f = this.cur, to = $('#fmWlTo').value.trim();
    if (!to) { toast('Type who it goes to: callsigns, tactical addresses or email addresses.', true); $('#fmWlTo').focus(); return; }
    if (f.type === '213' && !(d['7'] || '').trim()) { toast('Type the message first.', true); return; }
    const b = $('#fmSend'); if (b.disabled) return; b.disabled = true;
    try {
      const m = await this.wlMessage(f.type, d), r = await WLM.call('compose', {to, cc:'', subject:m.subject, body:m.body, replyTo:'', files:m.files});
      if (d[INC.key(f.type)]) { INC.cur = d[INC.key(f.type)]; INC.keep(); }
      const g = await api('/api/forms', {action:'winlink', id:f.id || '', type:f.type, subject:this.subject(f.type, d), data:d, to, mid:r.mid, box:r.review ? 'review' : 'out', inc:INC.of({type:f.type, data:d}), root:f.root || '', ver:f.ver || 0});
      this.onEvent(g); this.box = 'out'; await this.open(g.id, true); WLM.status().then(() => this.wlRedraw());
      toast(r.review ? 'Sent to the Control Station for review.' : 'In the Winlink Outbox.' + (m.left.length ? ' Winlink\'s form has no box for: ' + m.left.join(', ') + '. It\'s in the message text.' : ''));
    } catch(e){ toast(e.message, true); if ($('#fmSend')) $('#fmSend').disabled = false; }
  },
  subject(type, d){ const def = FORMDEFS[type]; let s = (d[def.subj] || '').trim(); if (type === '213') s = s || (d['7'] || '').trim().slice(0, 60); return s.slice(0, 120); },
  // a period typed on one form: the incident's, if it has none yet; otherwise it asks
  async perAsk(d){
    if (this.cur.root) return; const type = this.cur.type, x = INC.get(d[INC.key(type)] || ''), p = INC.perGet(type, d); if (!x || !p || !(p.tf || p.dt || p.tt) || INC.same(p, x.per) || (x.per && ICAL.ms(p.df, p.tf) >= ICAL.ms(x.per.dt, x.per.tt))) return;   // one for a later period is meant to differ

    if (!x.per || await ASK.yes('Use this operational period on every form for ' + x.name + '?\n\n' + INC.perText(p) + '\n\nThe incident has ' + INC.perText(x.per) + ' now. Cancel keeps it on this form only.', 'Use on every form')) INC.setPer(x, p, false, true);
  },
  async save(send){
    const d = this.collect(), to = send ? $('#fmTo').value : '';
    if (send && !to) { toast('Choose who it goes to.', true); $('#fmTo').focus(); return; }
    if (send && /^sh:/.test(to)) { await this.perAsk(d); return SHR.sendForm(d, to.slice(3)); }
    if (send && to === 'wl:') { await this.perAsk(d); return this.sendWinlink(d); }
    if (this.cur.type === '213' && send && !(d['7'] || '').trim()) { toast('Type the message first.', true); return; }
    await this.perAsk(d);
    if (d[INC.key(this.cur.type)]) { INC.cur = d[INC.key(this.cur.type)]; INC.keep(); }
    try { const r = await api('/api/forms', {action:send ? 'send' : 'save', id:this.cur.id || '', type:this.cur.type, subject:this.subject(this.cur.type, d), data:d, to, inc:INC.of({type:this.cur.type, data:d}), root:this.cur.root || '', ver:this.cur.ver || 0}); this.onEvent(r); this.box = send ? 'out' : 'draft'; this.open(r.id, true); toast(send ? 'Sent to ' + r.toName + '.' + (r.inc ? ' It\'s on the incident calendar too.' : '') : 'Draft saved.'); }
    catch(e){ toast(e.message, true); }
  },
  async reply(){
    const r = {}; $('#fmPane').querySelectorAll('[id^="rp_"]').forEach(el => r[el.dataset.k] = el.value);
    if (!(r['9'] || '').trim()) { toast('Type the reply first.', true); return; }
    if (this.cur.via === 'wl') {
      const f = this.cur; try {
        const m = await this.wlMessage(f.type, f.data || {}, r); await WLM.call('compose', {to:f.fromName, cc:'', subject:('Re: ' + m.subject).slice(0, 128), body:m.body, replyTo:f.wlMid || '', files:m.files});
        this.onEvent(await api('/api/forms', {action:'replied', id:f.id, reply:r})); this.open(f.id, true); toast('Your reply to ' + f.fromName + ' is in the Winlink Outbox.');
      } catch(e){ toast(e.message, true); } return;
    }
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
    (CHAT.list || []).forEach(e => { if (!e.ts || e.ts < from || e.ts > to) return; rows.push([e.ts, e.dir === 'out' ? me : (e.fromCall || e.fromName), '', e.dir === 'out' ? (e.to === '*' ? 'All stations' : e.toName) : me, '', 'CommsUnit chat message']); });   // 3.74.0: who, when and to whom, not what was said
    this.list.filter(f => f.dir !== 'draft' && f.ts >= from && f.ts <= to).forEach(f => rows.push([f.ts, f.dir === 'out' ? me : (f.fromCall || f.fromName), '', f.dir === 'out' ? f.toName : me, '', formTag(f.type) + ': ' + (f.subject || '')]));
    rows.sort((a, b) => a[0] - b[0]);
    const have = new Set((d['5'] || []).map(r => r.join('|')));
    const add = rows.map(r => [new Date(r[0]).toTimeString().slice(0, 5)].concat(r.slice(1).map(String))).filter(r => !have.has(r.join('|')));
    d['5'] = (d['5'] || []).concat(add); this.cur.data = d; const f = FORMDEFS['309'].fields.find(x => x.k === '5'), save = f.rows; f.rows = Math.max(15, d['5'].length + 2); this.pane(); f.rows = save;
    toast(add.length ? 'Added ' + add.length + ' entr' + (add.length === 1 ? 'y' : 'ies') + ' from this station.' : 'Nothing new in that operational period.');
  },
  // One form as printable HTML (the page body), FEMA-style boxes.
  printBody(f, data, mark){
    if (f.type === 'WINLNK') return `<div class="page"><h1>${esc(data.name || 'Winlink form')}</h1><pre style="white-space:pre-wrap;font:11px Consolas,monospace">${esc(data.body || '')}</pre><div class="foot"><span>Winlink form</span><span>${f.dir === 'in' ? 'Received from ' + esc(f.fromName) : 'To ' + esc(f.toName)} ${this.when(f.ts)}</span><span>Printed from CommsUnit ${localDay(new Date())} ${T24.at(new Date())}</span></div></div>`;
    const def = FORMDEFS[f.type]; if (!def) return '';
    const cell = (fl, d) => { if (fl.t === 'head') return `<td colspan="6" class="h"><div class="l">${esc(fl.l)}</div></td>`; const v = d[fl.k], lab = (fl.n === '' ? '' : fl.k.replace(/\D.*$/, '') + '. ') + fl.l;
      if (fl.t === 'table') { const rows = (v || []).slice(); while (rows.length < (fl.rows || 5)) rows.push([]); return `<td colspan="${fl.w || 6}" class="t"><div class="l">${esc(lab)}</div><table class="in">${this.widths(fl)}<tr>${fl.num ? '<th>#</th>' : ''}${fl.cols.map(c => `<th>${esc(c)}</th>`).join('')}</tr>${rows.map((r, n) => '<tr>' + (fl.num ? `<td>${n + 1}</td>` : '') + fl.cols.map((c, i) => `<td>${esc(r[i] || '')}</td>`).join('') + '</tr>').join('')}</table></td>`; }
      const val = fl.t === 'check' ? fl.opts.map(o => ((v || '').split('|').includes(o) ? '☒ ' : '☐ ') + esc(o)).join('&nbsp;&nbsp; ') : esc(v || '');
      return `<td colspan="${fl.w || 6}"><div class="l">${esc(lab)}</div><div class="v${fl.t === 'area' ? ' a' : ''}">${val}</div></td>`; };
    const rowsOf = (fields, d) => { const out = []; let row = [], w = 0; fields.forEach(fl => { const fw = fl.w || 6; if (w + fw > 6) { out.push(row); row = []; w = 0; } row.push(cell(fl, d)); w += fw; }); if (row.length) out.push(row); return out.map(r => '<tr>' + r.join('') + '</tr>').join(''); };
    let rep = ''; if (def.reply) { const r = f.dir === 'out' && !f.reply ? ((f.replies || [])[0] || {}).reply : f.reply; rep = rowsOf(def.reply, r || {}); }
    return `<div class="page${def.land ? ' land' : ''}">${mark ? `<div class="draftmark">${esc(mark)}</div>` : ''}<h1>${esc(def.title)}</h1><table class="f"><colgroup>${'<col>'.repeat(6)}</colgroup>${rowsOf(def.fields, data)}${rep}</table>${def.chart ? orgChart(data[def.chart]) : ''}
      <div class="foot"><span>${esc(formTag(f.type))}</span><span>${f.dir === 'in' ? 'Received from ' + esc(f.fromName) + ' ' + this.when(f.ts) : f.dir === 'out' ? 'Sent to ' + esc(f.toName) + ' ' + this.when(f.ts) : ''}</span><span>Printed from CommsUnit ${localDay(new Date())} ${T24.at(new Date())}</span></div></div>`;
  },
  printWin(title, pages, land){
    const html = this.printHtml(title, pages, land);
    const w = window.open('', '_blank'); if (!w) { toast('Allow pop-ups for CommsUnit to print.', true); return; } w.document.write(html); w.document.close();
  },
  printHtml(title, pages, land, quiet){
    return `<!DOCTYPE html><html><head><meta charset="utf-8"><title>${esc(title)}</title><style>
      @page{size:letter ${land ? 'landscape' : 'portrait'};margin:0.5in}@page land{size:letter landscape}@page port{size:letter portrait}.page{page:port;position:relative}.page.land{page:land}.draftmark{float:right;border:2px solid #000;padding:2px 10px;font-weight:bold;font-size:13px}body{font:11px Arial,Helvetica,sans-serif;color:#000;margin:0}
      .page{page-break-after:always}.page:last-child{page-break-after:auto}
      h1{font-size:15px;margin:0 0 6px;text-transform:uppercase}table.f{width:100%;border-collapse:collapse;table-layout:fixed}table.f>tbody>tr>td{border:1px solid #000;vertical-align:top;padding:3px 5px}
      .l{font-size:9.5px;font-weight:bold}td.h{background:#eee}.v{min-height:15px;white-space:pre-wrap}.v.a{min-height:90px}
      table.in{width:100%;border-collapse:collapse;margin-top:3px}table.in th,table.in td{border:1px solid #000;padding:2px 3px;font-size:9.5px;height:14px;text-align:left;vertical-align:top}table.in th{background:#eee}
      .foot{margin-top:6px;font-size:9px;display:flex;justify-content:space-between}
      .cover h1{font-size:22px;margin:1.2in 0 10px}.cover .big{font-size:16px;margin:4px 0}.cover ol{font-size:13px;line-height:1.8}${OCHART_CSS}</style></head><body>
      ${pages.join('')}${quiet ? '' : '<script>window.onload=()=>setTimeout(()=>window.print(),200)<\/script>'}</body></html>`;
  },
  print(){
    const f = this.cur, def = FORMDEFS[f.type] || {title:(f.data || {}).name}, data = this.draft ? this.collect() : f.data || {};
    this.printWin(def.title + (f.subject ? ' - ' + f.subject : ''), [this.printBody(f, data)], def.land);
  },
  // 3.73.0: every form for an incident, in one printout and one file. Drafts are marked.
  async pack(){
    const x = INC.get(INC.cur); if (!x) { toast('Choose an incident first.', true); return; } const rank = t => { const i = FORMORDER().indexOf(t); return i < 0 ? 999 : i; };
    const l = INC.forms(x.name).sort((a, b) => rank(a.type) - rank(b.type) || (a.ts || 0) - (b.ts || 0)); if (!l.length) { toast('No forms for ' + x.name + ' yet.', true); return; }
    const name = INC.full(x.name), what = f => (f.type === 'WINLNK' ? (f.data || {}).name + ' (Winlink)' : formTag(f.type) + ' ' + ((FORMDEFS[f.type] || {}).name || '')), st = f => f.dir === 'draft' ? 'draft, ' + this.when(f.ts) : f.dir === 'in' ? 'from ' + f.fromName + ', ' + this.when(f.ts) : 'to ' + f.toName + ', ' + this.when(f.ts), n = l.filter(f => f.dir === 'draft').length;
    const cover = `<div class="page cover"><h1>Incident Forms</h1><div class="big"><b>${esc(name)}</b></div>${x.per ? `<div class="big">Operational Period: ${esc(INC.perText(x.per))}</div>` : ''}<div class="big">${l.length} form${l.length === 1 ? '' : 's'}${n ? ', ' + n + ' of them draft' + (n === 1 ? '' : 's') : ''}</div>
      <ol>${l.map(f => `<li>${esc(what(f))}: ${esc(st(f))}</li>`).join('')}</ol><div class="foot"><span></span><span>Printed from CommsUnit ${localDay(new Date())} ${T24.at(new Date())}</span></div></div>`;
    const pages = [cover].concat(l.map(f => this.printBody(f, f.data || {}, f.dir === 'draft' ? 'DRAFT' : ''))), title = 'Incident Forms - ' + name, base = ('Incident Forms ' + name).replace(/[^A-Za-z0-9 _-]/g, '').slice(0, 80) + ' ' + localDay(new Date());
    const how = await FMPICK.ask('Package ' + name, l.length + ' form' + (l.length === 1 ? '' : 's') + (n ? ', including ' + n + ' draft' + (n === 1 ? '' : 's') + ', marked DRAFT' : '') + '.', [['print', 'Print or save as PDF'], ['zip', 'Save as a file (.zip)']]); if (!how) return;
    if (how === 'print') { this.printWin(title, pages, false); return; }
    const keep = l.map(f => ({id:f.id, type:f.type, subject:f.subject || '', data:f.data || {}, ts:f.ts, dir:f.dir, fromName:f.dir === 'in' ? f.fromName : this.myName || MY.call || '', reply:f.reply || ((f.replies || [])[0] || {}).reply || null, replyBy:f.replyBy || '', inc:x.name, root:f.root || '', ver:f.ver || 0, who:f.who || ''}));
    try {
      const docs = []; for (const d of ICAL.docs.filter(d => d.have && INC.id(INC.parse(d.inc).name) === INC.id(x.name))) docs.push({name:'Document ' + (docs.length + 1) + ' ' + d.fname, b64:await ICAL.b64(await (await fetch('/api/incdocs?open=' + d.id + '&t=' + TOKEN)).blob())});
      const r = await api('/api/forms', {action:'zip', files:docs.concat([{name:base + '.html', text:this.printHtml(title, pages, false, true)}, {name:'CommsUnit-forms.json', text:JSON.stringify({commsunit:'forms', v:1, incident:name, mission:x.mission || '', per:x.per || null, made:Date.now(), forms:keep})}, {name:'Read me.txt', text:'Every form for ' + name + ', from CommsUnit.\r\n\r\nOpen the .html file in a browser to read or print them.\r\nIn CommsUnit: Forms, Open a package, and choose this .zip file.\r\n'}])});
      const b = atob(r.b64), u = new Uint8Array(b.length); for (let i = 0; i < b.length; i++) u[i] = b.charCodeAt(i); const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([u], {type:'application/zip'})); a.download = base + '.zip'; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 60000); toast('Saved ' + base + '.zip in your Downloads.');
    } catch(e){ toast(e.message, true); }
  },
  async packIn(file){
    if (!file) return; if (file.size > 40 * 1048576) { toast('That file is too big.', true); return; }
    try {
      const b64 = await new Promise((ok, no) => { const r = new FileReader(); r.onload = () => ok(String(r.result).split(',')[1] || ''); r.onerror = no; r.readAsDataURL(file); }), p = JSON.parse((await api('/api/forms', {action:'unzip', b64})).text);
      if (p.commsunit !== 'forms' || !Array.isArray(p.forms)) throw new Error('That isn\'t a package of forms from CommsUnit.'); let n = 0;
      for (const f of p.forms.slice(0, 2000)) { if (this.list.some(x => x.id === f.id)) continue; const r = await api('/api/forms', {action:'keep', via:'pkg', inc:f.inc || p.incident || '', root:f.root || '', ver:f.ver || 0, who:f.who || '', id:f.id, type:f.type, subject:f.subject, data:f.data, ts:f.ts, fromName:(f.fromName || 'a package') + (f.dir === 'draft' ? ' (draft)' : ''), reply:f.reply, replyBy:f.replyBy}); this.onEvent(r); n++; }
      const x = INC.learn(p.incident || ''); if (x) { if (p.per && !x.per) x.per = p.per; INC.cur = x.name; INC.keep(); } this.box = 'all'; this.render(); toast(n ? n + ' form' + (n === 1 ? '' : 's') + ' added for ' + (p.incident || 'the incident') + '.' : 'You already have every form in that package.');
    } catch(e){ toast(e.message, true); }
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
      <div class="foot"><span></span><span>Printed from CommsUnit ${localDay(new Date())} ${T24.at(new Date())}</span></div></div>`;
    this.printWin('Incident Action Plan - ' + (inc || 'Incident'), [cover].concat(parts.map(f => this.printBody(f, f.data || {}))), false);
  }
};
// 3.72.0: a click in an empty time box of the net log puts in the time, as in Winlink's
$('#fmPane').addEventListener('click', e => { const i = e.target.closest('input[data-tk]'); if (!i || i.value || !FORMS.cur) return; const f = FORMDEFS[FORMS.cur.type].fields.find(x => x.k === i.dataset.tk); if (f && f.clk && f.clk.includes(+i.dataset.c)) i.value = new Date().toTimeString().slice(0, 5); });
$('#fmPane').addEventListener('change', e => {
  const i = e.target, def = FORMS.cur && FORMDEFS[FORMS.cur.type]; if (!def || i.tagName !== 'INPUT' || !i.value.trim()) return;
  const f = def.fields.concat(def.reply || []).find(x => x.k === (i.dataset.k || i.dataset.tk)); if (!f) return; const col = i.dataset.tk ? f.cols[+i.dataset.c] : '';
  if (f.t === 'time' || T24.ONLY.test(col)) { const v = T24.one(i.value); if (v) i.value = v; else if (f.t === 'time') toast('That isn\'t a time. Use 24-hour time, like 19:30.', true); else i.value = T24.within(i.value); }
  else if (f.t === 'dt' || (T24.SOME.test(col) && !T24.NOT.test(col))) i.value = T24.within(i.value);
});
$('#fmInc').onchange = e => { const v = e.target.value; e.target.blur(); if (v === '+') INC.add(); else { INC.cur = v; FORMS.render(); } };
$('#fmMsn').onclick = () => INC.number();
$('#fmNew').onclick = () => WLF.leave().then(y => { if (y) FORMS.blank(); FORMS.render(); });
$('#fmPer').onclick = () => INC.perBox($('#fmPerBox').hidden); $('#fmPkg').onclick = () => FORMS.pack(); $('#fmIncDel').onclick = () => INC.remove(); $('#fmPkgIn').onclick = () => $('#fmPkgFile').click(); $('#fmPkgFile').onchange = () => { FORMS.packIn($('#fmPkgFile').files[0]); $('#fmPkgFile').value = ''; };
$('#fmPerBox').addEventListener('click', e => { const i = e.target.id; if (i === 'fpSave') INC.perSave(); else if (i === 'fpNext') INC.perNext(); else if (i === 'fpNo') INC.perBox(false); });
$('#fmPane').addEventListener('click', async e => {
  const t = e.target, n = t.closest('[data-now]'); if (n) { const i = document.getElementById(n.dataset.now), d = new Date(); i.value = localDay(d) + ' ' + T24.at(d); i.dispatchEvent(new Event('input', {bubbles:true})); return; }
  if (t.closest('[data-wlpw]')) WLM.fixPassword(); else if (t.closest('[data-wlnow]')) WLM.sendNow(); else if (t.closest('[data-wlown]')) WLF.show(FORMS.cur, true).catch(x => toast(x.message, true));
  else if (t.closest('[data-wlback2]')) { try { await WLM.call('archive', {box:'out', mid:FORMS.cur.wlMid}); const id = FORMS.cur.id; await FORMS.wlCheck(); if (FORMS.list.some(f => f.id === id)) FORMS.open(id); toast('Out of the Outbox. It\'s a draft again.'); } catch(x){ toast(x.message, true); } }
});
setInterval(() => FORMS.wlCheck(), 60000);
$('#fmPane').addEventListener('click', e => { if (e.target.id === 'fmCancel') FORMS.cancel(); });
$('#fmIap').onclick = () => FORMS.printIap();
{ const st = document.createElement('style'); st.textContent = OCHART_CSS.replace(/#888/g, 'var(--line2)') + '.fbody .ochart{overflow-x:auto}'; document.head.appendChild(st); }
/* ------------------------------------------------ Winlink mail (3.23): Pat does the sessions; with a Control Station, its mailbox is shared */
function wlEvery(cur){ const l = [0, 5, 10, 15, 30, 60, 120]; if (cur > 0 && !l.includes(cur)) l.push(cur); return l.sort((a, b) => a - b).map(m => `<option value="${m}"${m === cur ? ' selected' : ''}>${m ? m + ' minutes' : 'Only when I click'}</option>`).join(''); }
